using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Protocol;
using QuickbaseNet;
using QuickbaseNet.Mcp;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the Quickbase MCP server.</summary>
public static class QuickbaseMcpServiceCollectionExtensions
{
    private const string Instructions =
        "Reads and changes Quickbase data. Start with get_app or list_tables to find table IDs, then describe_table " +
        "before filtering so you use real field labels. Filters are structured: a list of conditions with field, operator " +
        "and value. Writes take two steps. preview_upsert or preview_delete returns a change_id, then apply_upsert or " +
        "apply_delete uses it. Show the user the preview and get their agreement before applying. get_file reads an " +
        "attached file, and preview_attach_file then apply_attach_file adds one.";

    /// <summary>Registers tools, prompts, resources and the services they use.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="settings">Validated settings.</param>
    /// <param name="configureClient">Changes to the Quickbase client options, such as a token source.</param>
    /// <returns>The MCP builder, for adding a transport.</returns>
    public static IMcpServerBuilder AddQuickbaseMcp(this IServiceCollection services, ServerSettings settings, Action<QuickbaseOptions>? configureClient = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);

        services.AddSingleton(settings);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICaller, LocalCaller>();
        services.TryAddSingleton(_ => AuditLog.Open(settings.AuditLog));
        services.AddMemoryCache();
        services.AddDistributedMemoryCache();
        services.TryAddSingleton<ChangeStore>();
        services.TryAddTransient<AppCatalog>();
        services.TryAddTransient<SchemaCache>();
        services.TryAddTransient<ToolCalls>();

        services.AddQuickbase(options =>
        {
            options.Realm = settings.Realm;
            options.UserToken = settings.UserToken;
            options.UserAgent = "QuickbaseNet.Mcp/" + McpTelemetry.Version;
            configureClient?.Invoke(options);
        });

        var builder = services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation { Name = "quickbase", Title = "Quickbase", Version = McpTelemetry.Version };
                options.ServerInstructions = Instructions;
            })
            .WithTools<QuickbaseTools>(McpJson.ToolOptions)
            .WithPrompts<QuickbasePrompts>(McpJson.ToolOptions)
            .WithResources<SchemaResources>()
            .WithListResourcesHandler((context, cancellationToken) =>
            {
                var provider = context.Services ?? throw new InvalidOperationException("Request services are not available.");
                var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger<SchemaResources>();
                return SchemaResources.ListAsync(provider.GetRequiredService<AppCatalog>(), settings, logger, cancellationToken);
            });

        if (settings.Mode == AccessMode.Write)
        {
            builder.WithTools<ChangeTools>(McpJson.ToolOptions);
        }

        return builder;
    }
}
