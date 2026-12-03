using System.Security.Claims;
using System.Threading.RateLimiting;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Azure.Security.KeyVault.Secrets;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Server;
using QuickbaseNet;
using QuickbaseNet.Mcp;
using QuickbaseNet.Mcp.Http;

const string RateLimitPolicy = "per-caller";

var builder = WebApplication.CreateBuilder(args);

ServerSettings settings;
HostSettings host;
try
{
    settings = ServerSettings.Load(builder.Configuration, requireToken: false);
    host = HostSettings.Load(builder.Configuration, settings, builder.Environment.IsDevelopment());
}
catch (SettingsException ex)
{
    await Console.Error.WriteLineAsync(ex.Message);
    return 1;
}

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICaller, EntraCaller>();

if (builder.Configuration.GetConnectionString("Redis") is { Length: > 0 } redis)
{
    builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redis);
}

VaultToken? vault = null;
if (host.KeyVaultUri is { } vaultUri)
{
    vault = new VaultToken(new SecretClient(vaultUri, new DefaultAzureCredential()), host.SecretName, TimeProvider.System);
    builder.Services.AddSingleton(vault);
}

builder.Services
    .AddQuickbaseMcp(settings, options =>
    {
        if (vault is not null)
        {
            options.TokenSource = vault.GetAsync;
        }
    })
    .WithHttpTransport(options =>
    {
        options.SessionMode = HttpServerSessionMode.Stateless;
        options.ConfigureSessionOptions = HideWriteTools;
    });

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.Authority = host.Authority;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidAudiences = [host.ClientId, "api://" + host.ClientId],

            // v1 and v2 access tokens use different issuers. Which one a client gets depends on the app registration.
            ValidIssuers = [host.Authority, $"https://sts.windows.net/{host.TenantId}/"],
            NameClaimType = "name",
            RoleClaimType = "roles",
        };
    })
    .AddMcp(options => options.ResourceMetadata = new()
    {
        ResourceName = "Quickbase MCP server",
        AuthorizationServers = [host.Authority],
        ScopesSupported = [$"api://{host.ClientId}/user_impersonation"],
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Roles.McpPolicy, policy => policy.RequireRole(Roles.Read, Roles.Write));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue("oid") ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = host.RequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

// Container Apps ends TLS at its ingress. Without this the resource metadata would advertise http:// URLs.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var telemetry = builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(McpTelemetry.ActivitySourceName, QuickbaseTelemetry.ActivitySourceName))
    .WithMetrics(metrics => metrics.AddMeter(McpTelemetry.MeterName, QuickbaseTelemetry.MeterName));

if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    telemetry.UseAzureMonitor();
}

var app = builder.Build();

app.UseForwardedHeaders();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/healthz", () => "ok").AllowAnonymous();
app.MapMcp("/mcp").RequireAuthorization(Roles.McpPolicy).RequireRateLimiting(RateLimitPolicy);

await app.RunAsync();
return 0;

// Stateless mode builds fresh options for every request, so trimming the list here only affects this caller.
static Task HideWriteTools(HttpContext context, McpServerOptions options, CancellationToken cancellationToken)
{
    if (!context.User.IsInRole(Roles.Write) && options.ToolCollection is { } tools)
    {
        var readOnly = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var tool in tools.Where(t => !ChangeTools.Names.Contains(t.ProtocolTool.Name)))
        {
            readOnly.Add(tool);
        }

        options.ToolCollection = readOnly;
    }

    return Task.CompletedTask;
}
