using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace QuickbaseNet.Mcp;

/// <summary>Table schemas as MCP resources.</summary>
[McpServerResourceType]
public sealed class SchemaResources(SchemaCache schemas)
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
    public static async ValueTask<ListResourcesResult> ListAsync(AppCatalog catalog, ServerSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);
        var result = new ListResourcesResult();
        foreach (var appId in settings.AllowedApps)
        {
            foreach (var table in await catalog.ListTablesAsync(appId, cancellationToken).ConfigureAwait(false))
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
}
