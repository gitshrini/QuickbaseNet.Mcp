using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuickbaseNet.Mcp;

/// <summary>Turns Quickbase records into compact JSON keyed by label.</summary>
/// <remarks>Fields missing from the visible schema, hidden ones included, are dropped.</remarks>
public sealed class RecordShaper(TableSchema schema)
{
    /// <summary>Longest text value returned before it is cut.</summary>
    public const int MaxTextLength = 500;

    /// <summary>Key that lists the labels whose text was cut.</summary>
    public const string TruncatedKey = "_truncated";

    /// <summary>Shapes one record.</summary>
    public JsonObject Shape(Record record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var row = new JsonObject();
        JsonArray? truncated = null;

        foreach (var (fid, value) in record)
        {
            if (schema.Find(fid) is not { } field)
            {
                continue;
            }

            row[field.Label] = Value(value, field, out var cut);
            if (cut)
            {
                (truncated ??= []).Add((JsonNode)field.Label);
            }
        }

        if (truncated is not null)
        {
            row[TruncatedKey] = truncated;
        }

        return row;
    }

    /// <summary>Shapes many records.</summary>
    public JsonArray ShapeAll(IEnumerable<Record> records) => [.. records.Select(r => (JsonNode)Shape(r))];

    /// <summary>Converts one value the way <see cref="Shape"/> does.</summary>
    public static JsonNode? Value(JsonElement value, SchemaField field, out bool truncated)
    {
        ArgumentNullException.ThrowIfNull(field);
        truncated = false;
        switch (value.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined:
                return null;
            case JsonValueKind.String:
                var text = value.GetString()!;
                if (text.Length == 0)
                {
                    return null;
                }

                if (field.Kind is FieldKind.Date or FieldKind.DateTime && Iso(text, field.Kind) is { } date)
                {
                    return date;
                }

                if (text.Length > MaxTextLength)
                {
                    truncated = true;
                    return text[..MaxTextLength];
                }

                return text;
            case JsonValueKind.Object:
                return Compact(value);
            case JsonValueKind.Array:
                return new JsonArray([.. value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object ? Compact(item) : JsonValue.Create(item))]);
            default:
                return JsonValue.Create(value);
        }
    }

    private static string? Iso(string text, FieldKind kind)
    {
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return null;
        }

        return kind == FieldKind.Date
            ? parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : parsed.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    // User fields come back as {id, email, name} and file fields as {url, versions}. The model only needs a readable name.
    private static JsonNode? Compact(JsonElement value)
    {
        foreach (var key in (ReadOnlySpan<string>)["name", "email", "id"])
        {
            if (value.TryGetProperty(key, out var part) && part.ValueKind == JsonValueKind.String && part.GetString() is { Length: > 0 } found)
            {
                return found;
            }
        }

        if (value.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array && versions.GetArrayLength() > 0
            && versions[versions.GetArrayLength() - 1].TryGetProperty("fileName", out var fileName))
        {
            return fileName.GetString();
        }

        return JsonObject.Create(value);
    }
}
