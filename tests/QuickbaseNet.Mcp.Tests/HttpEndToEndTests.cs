using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using QuickbaseNet.Mcp.Http;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public sealed class HttpEndToEndTests : IDisposable
{
    private const string TenantId = "00000000-0000-0000-0000-00000000aaaa";
    private const string ClientId = "00000000-0000-0000-0000-00000000bbbb";
    private static readonly SymmetricSecurityKey s_key = new(Encoding.UTF8.GetBytes("test-signing-key-that-is-long-enough-for-hs256"));

    private readonly FakeQuickbase _realm = SampleRealm.Create();
    private readonly StringWriter _audit = new();
    private WebApplicationFactory<EntraCaller>? _factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_check_needs_no_token()
    {
        using var http = Factory("read").CreateClient();

        var response = await http.GetAsync(new Uri("/healthz", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Missing_token_gets_401_with_resource_metadata()
    {
        using var http = Factory("read").CreateClient();

        var response = await http.PostAsync(new Uri("/mcp", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("resource_metadata", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Token_without_a_quickbase_role_gets_403()
    {
        using var http = Factory("write").CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token());

        var response = await http.PostAsync(new Uri("/mcp", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Token_for_another_audience_gets_401()
    {
        using var http = Factory("write").CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(Roles.Write, audience: "api://someone-else"));

        var response = await http.PostAsync(new Uri("/mcp", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Read_role_sees_read_tools_only_even_in_write_mode()
    {
        await using var client = await ConnectAsync("write", Roles.Read);

        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        var count = await client.CallToolAsync("count_records", new Dictionary<string, object?> { ["table"] = SampleRealm.Projects }, cancellationToken: Ct);
        var apply = await Record(() => client.CallToolAsync("apply_delete", new Dictionary<string, object?> { ["changeId"] = "0123456789abcdef01234567" }, cancellationToken: Ct).AsTask());

        Assert.Equal(6, tools.Count);
        Assert.DoesNotContain(tools, t => ChangeTools.Names.Contains(t.Name));
        Assert.Equal("""{"totalRecords":5}""", Text(count));
        Assert.IsType<McpProtocolException>(apply);
    }

    [Fact]
    public async Task Write_role_can_preview_and_apply()
    {
        await using var client = await ConnectAsync("write", Roles.Write);

        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        var preview = JsonNode.Parse(Text(await client.CallToolAsync("preview_upsert", new Dictionary<string, object?>
        {
            ["table"] = SampleRealm.Tasks,
            ["records"] = JsonElement.Parse("""[{"Record ID#": 1, "Done": true}, {"Record ID#": 2, "Done": true}, {"Record ID#": 3, "Done": true}]"""),
        }, cancellationToken: Ct)))!;
        var applied = await client.CallToolAsync("apply_upsert", new Dictionary<string, object?> { ["changeId"] = preview["change_id"]!.GetValue<string>() }, cancellationToken: Ct);

        Assert.Equal(10, tools.Count);
        Assert.Equal("0 creates, 2 updates, 1 unchanged. No problems.", preview["summary"]!.GetValue<string>());
        Assert.StartsWith("Created 0, updated 2, unchanged 1.", JsonNode.Parse(Text(applied))!["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.All(_realm.Records[SampleRealm.Tasks], r => Assert.Equal("true", Where.Text(r[7])));
    }

    [Fact]
    public async Task Read_mode_hides_write_tools_from_writers_too()
    {
        await using var client = await ConnectAsync("read", Roles.Write);

        var tools = await client.ListToolsAsync(cancellationToken: Ct);

        Assert.Equal(6, tools.Count);
    }

    [Fact]
    public async Task Audit_entries_carry_the_entra_object_id()
    {
        await using var client = await ConnectAsync("read", Roles.Read, objectId: "11111111-2222-3333-4444-555555555555");

        await client.CallToolAsync("list_tables", cancellationToken: Ct);

        var entry = JsonNode.Parse(_audit.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Last())!;
        Assert.Equal("11111111-2222-3333-4444-555555555555", entry["caller"]!.GetValue<string>());
        Assert.Equal("list_tables", entry["tool"]!.GetValue<string>());
    }

    [Fact]
    public async Task Change_ids_cannot_be_used_by_another_caller()
    {
        await using var alice = await ConnectAsync("write", Roles.Write, objectId: "alice");
        var preview = JsonNode.Parse(Text(await alice.CallToolAsync("preview_delete", new Dictionary<string, object?>
        {
            ["table"] = SampleRealm.Tasks,
            ["where"] = "{7.EX.'true'}",
        }, cancellationToken: Ct)))!;

        await using var bob = await ConnectAsync("write", Roles.Write, objectId: "bob");
        var stolen = await bob.CallToolAsync("apply_delete", new Dictionary<string, object?> { ["changeId"] = preview["change_id"]!.GetValue<string>() }, cancellationToken: Ct);

        Assert.True(stolen.IsError);
        Assert.Contains("is unknown or expired", Text(stolen), StringComparison.Ordinal);
        Assert.Equal(3, _realm.Records[SampleRealm.Tasks].Count);
    }

    public void Dispose()
    {
        _factory?.Dispose();
        _audit.Dispose();
    }

    private WebApplicationFactory<EntraCaller> Factory(string mode)
    {
        _factory ??= new WebApplicationFactory<EntraCaller>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Development");
            web.UseSetting("Entra:TenantId", TenantId);
            web.UseSetting("Entra:ClientId", ClientId);
            web.UseSetting("QB_REALM", "fake.quickbase.com");
            web.UseSetting("QB_USER_TOKEN", "test-token");
            web.UseSetting("QB_ALLOWED_APPS", SampleRealm.AppId);
            web.UseSetting("QB_HIDDEN_FIELDS", "Salary");
            web.UseSetting("QB_MODE", mode);
            web.UseSetting("QB_AUDIT_LOG", "");
            web.ConfigureTestServices(services =>
            {
                services.AddTransient(_ => _realm.CreateClient());
                services.AddSingleton(new AuditLog(_audit));
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    options.TokenValidationParameters.IssuerSigningKey = s_key;
                });
            });
        });

        return _factory;
    }

    private async Task<McpClient> ConnectAsync(string mode, string role, string objectId = "user-1")
    {
        var factory = Factory(mode);
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(role, objectId));
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(factory.Server.BaseAddress, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            http,
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: Ct);
    }

    private static string Issuer => $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private static string Token(string? role = null, string objectId = "user-1", string audience = ClientId)
    {
        var claims = new Dictionary<string, object> { ["oid"] = objectId, ["name"] = "Test User" };
        if (role is not null)
        {
            claims["roles"] = new[] { role };
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(s_key, SecurityAlgorithms.HmacSha256),
        });
    }

    private static async Task<Exception?> Record(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(result.Content.Single()).Text;
}
