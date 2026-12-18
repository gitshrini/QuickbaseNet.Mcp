using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuickbaseNet.Mcp;

/// <summary>Checks and normalizes values the model wants to write.</summary>
internal static class RowValues
{
    private static readonly JsonElement s_null = JsonElement.Parse("null");

    /// <summary>Converts a model value to what Quickbase expects for the field.</summary>
    /// <returns>The value. Null when <paramref name="problem"/> is set.</returns>
    public static JsonElement? Normalize(JsonNode? node, SchemaField field, out string? problem, out string? warning)
    {
        problem = null;
        warning = null;

        if (node is null)
        {
            return s_null;
        }

        var value = JsonElement.Parse(node.ToJsonString());
        switch (field.Kind)
        {
            case FieldKind.Text:
                var text = value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                    _ => null,
                };

                if (text is null)
                {
                    problem = $"{field.Label} takes text, got {value.GetRawText()}.";
                    return null;
                }

                if (field.Type == "text-multiple-choice" && field.Choices is { Count: > 0 } choices && text.Length > 0 && !choices.Contains(text, StringComparer.Ordinal))
                {
                    warning = $"'{text}' is not one of the choices for {field.Label} ({string.Join(", ", choices)}). Quickbase may reject it or add it as a new choice.";
                }

                return Element(JsonValue.Create(text));

            case FieldKind.Number:
                if (value.ValueKind == JsonValueKind.Number)
                {
                    return value;
                }

                if (value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                {
                    return Element(JsonValue.Create(number));
                }

                problem = $"{field.Label} takes a number, got {value.GetRawText()}.";
                return null;

            case FieldKind.Date or FieldKind.DateTime:
                if (value.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var stamp))
                {
                    return Element(JsonValue.Create(field.Kind == FieldKind.Date
                        ? stamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : stamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
                }

                problem = $"{field.Label} takes a date as YYYY-MM-DD{(field.Kind == FieldKind.DateTime ? " or an ISO 8601 date and time" : "")}, got {value.GetRawText()}.";
                return null;

            case FieldKind.Checkbox:
                if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    return value;
                }

                if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var flag))
                {
                    return Element(JsonValue.Create(flag));
                }

                problem = $"{field.Label} takes true or false, got {value.GetRawText()}.";
                return null;

            case FieldKind.List:
                if (value.ValueKind == JsonValueKind.String)
                {
                    return Element(new JsonArray((JsonNode)value.GetString()!));
                }

                if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String))
                {
                    return value;
                }

                problem = $"{field.Label} takes a list of text values, got {value.GetRawText()}.";
                return null;

            case FieldKind.User:
                var users = value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : new[] { value };
                if (users.Any(u => u.ValueKind != JsonValueKind.String))
                {
                    problem = $"{field.Label} takes a user ID or email address, got {value.GetRawText()}.";
                    return null;
                }

                // Quickbase takes user values as an object with an id rather than a bare string.
                JsonNode User(JsonElement u) => new JsonObject { ["id"] = u.GetString() };
                return field.Type == "multiuser"
                    ? Element(new JsonArray([.. users.Select(User)]))
                    : Element(User(users[0]));

            default:
                problem = field.Type == "file"
                    ? $"{field.Label} is a file field. Use preview_attach_file to add a file to it."
                    : $"{field.Label} is a {field.Type} field, which this server does not write.";
                return null;
        }
    }

    /// <summary>Text used to match a merge value against existing records.</summary>
    public static string? Key(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() is { Length: > 0 } text ? text : null,
        JsonValueKind.Number => value.TryGetDecimal(out var number) ? number.ToString(CultureInfo.InvariantCulture) : value.GetRawText(),
        JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        _ => null,
    };

    private static JsonElement Element(JsonNode? node) => JsonElement.Parse(node?.ToJsonString() ?? "null");
}
