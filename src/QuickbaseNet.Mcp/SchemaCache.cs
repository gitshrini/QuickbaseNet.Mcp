using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace QuickbaseNet.Mcp;

/// <summary>Table schemas, kept for ten minutes.</summary>
public sealed class SchemaCache(QuickbaseClient client, AppCatalog catalog, ServerSettings settings, IMemoryCache cache)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Gets the schema of an allowed table.</summary>
    public async Task<TableSchema> GetAsync(string tableId, CancellationToken cancellationToken)
    {
        var (appId, table) = await catalog.FindTableAsync(tableId, cancellationToken).ConfigureAwait(false);
        var schema = await cache.GetOrCreateAsync("qb:schema:" + table.Id, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            var fields = await client.Fields.ListAsync(table.Id, cancellationToken).ConfigureAwait(false);
            return new TableSchema(appId, table.Id, table.Name, table.KeyFieldId ?? 3, [.. fields.Select(f => ToSchemaField(table.Id, f))]);
        }).ConfigureAwait(false);

        return schema!;
    }

    private SchemaField ToSchemaField(string tableId, Field field) => new(
        field.Id,
        field.Label,
        field.FieldType,
        field.Required,
        field.Unique,
        field.IsReadOnly,
        Choices(field.Properties),
        settings.HiddenFields.Matches(tableId, field.Id, field.Label),
        field.AppearsByDefault);

    private static string[]? Choices(JsonElement? properties) =>
        properties is { ValueKind: JsonValueKind.Object } props
        && props.TryGetProperty("choices", out var choices)
        && choices.ValueKind == JsonValueKind.Array
            ? [.. choices.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.String).Select(c => c.GetString()!)]
            : null;
}
