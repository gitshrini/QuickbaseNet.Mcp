using System.ComponentModel;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace QuickbaseNet.Mcp;

/// <summary>Table schemas as MCP resources.</summary>
[McpServerResourceType]
public sealed partial class SchemaResources(SchemaCache schemas)
{
    /// <summary>URI template for a table schema.</summary>
    public const string UriTemplate = "quickbase://{appId}/{tableId}/schema";

    /// <summary>Reads one table schema.</summary>
    [McpServerResource(UriTemplate = UriTemplate, Name = "table_schema", Title = "Quickbase table schema", MimeType = "application/json")]
    [Description("Fields of an allowed Quickbase table: fid, label, type, required, unique and choices.")]
    public async Task<string> TableSchema(string appId, string tableId, CancellationToken cancellationToken)
    {
        var schema = await schemas.GetAsync(tableId, cancellationToken).ConfigureAwait(false);
        return schema.AppId == appId
            ? schema.ToJson().ToJsonString()
            : throw new McpException($"Table '{tableId}' is not in app '{appId}'.");
    }

    /// <summary>Lists one schema resource per allowed table.</summary>
    /// <remarks>An app Quickbase refuses is left out and logged, so one bad token or app ID does not hide the rest.</remarks>
    public static async ValueTask<ListResourcesResult> ListAsync(AppCatalog catalog, ServerSettings settings, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);
        var result = new ListResourcesResult();
        foreach (var appId in settings.AllowedApps)
        {
            IReadOnlyList<Table> tables;
            try
            {
                tables = await catalog.ListTablesAsync(appId, cancellationToken).ConfigureAwait(false);
            }
            catch (QuickbaseException ex)
            {
                TablesUnavailable(logger, appId, ex.Message);
                continue;
            }

            foreach (var table in tables)
            {
                result.Resources.Add(new Resource
                {
                    Uri = $"quickbase://{appId}/{table.Id}/schema",
                    Name = table.Name + " schema",
                    Description = $"Fields of the {table.Name} table.",
                    MimeType = "application/json",
                });
            }
        }

        return result;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Left app {AppId} out of the resource list: {Reason}")]
    private static partial void TablesUnavailable(ILogger logger, string appId, string reason);
}
