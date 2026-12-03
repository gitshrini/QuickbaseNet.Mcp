using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuickbaseNet.Mcp.Tests.Fakes;

/// <summary>Evaluates the subset of Quickbase query syntax the server produces.</summary>
public static class Where
{
    public static bool Matches(string? where, Dictionary<int, JsonNode?> row)
    {
        if (string.IsNullOrWhiteSpace(where))
        {
            return true;
        }

        var position = 0;
        return Expression(where, ref position, row);
    }

    public static string Text(JsonNode? node) => node switch
    {
        null => "",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value when value.GetValueKind() == JsonValueKind.Number => decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        JsonValue value => value.ToJsonString(),
        JsonArray array => string.Join(";", array.Select(Text)),
        JsonObject obj => Text(obj["email"] ?? obj["id"]),
        _ => node.ToJsonString(),
    };

    private static bool Expression(string text, ref int position, Dictionary<int, JsonNode?> row)
    {
        var result = Term(text, ref position, row);
        while (position < text.Length && text[position] != ')')
        {
            if (string.CompareOrdinal(text, position, "AND", 0, 3) == 0)
            {
                position += 3;
                result = Term(text, ref position, row) && result;
            }
            else if (string.CompareOrdinal(text, position, "OR", 0, 2) == 0)
            {
                position += 2;
                result = Term(text, ref position, row) || result;
            }
            else
            {
                throw new FormatException($"Unexpected text at {position} in {text}");
            }
        }

        return result;
    }

    private static bool Term(string text, ref int position, Dictionary<int, JsonNode?> row)
    {
        if (text[position] == '(')
        {
            position++;
            var inner = Expression(text, ref position, row);
            position++;
            return inner;
        }

        var close = position + 1;
        var inQuote = false;
        for (; close < text.Length; close++)
        {
            if (text[close] == '\\')
            {
                close++;
            }
            else if (text[close] == '\'')
            {
                inQuote = !inQuote;
            }
            else if (text[close] == '}' && !inQuote)
            {
                break;
            }
        }

        var condition = text[(position + 1)..close];
        position = close + 1;

        var first = condition.IndexOf('.', StringComparison.Ordinal);
        var second = condition.IndexOf('.', first + 1);
        var fid = int.Parse(condition[..first].Trim('\''), CultureInfo.InvariantCulture);
        var op = condition[(first + 1)..second];
        var value = condition[(second + 1)..].Trim('\'').Replace("\\'", "'", StringComparison.Ordinal);
        return Compare(row.GetValueOrDefault(fid), op, value);
    }

    private static bool Compare(JsonNode? node, string op, string value)
    {
        var actual = Text(node);
        var numeric = decimal.TryParse(actual, NumberStyles.Number, CultureInfo.InvariantCulture, out var a)
            & decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var b);
        var order = numeric ? a.CompareTo(b) : string.CompareOrdinal(actual.Length >= 10 && value.Length == 10 ? actual[..10] : actual, value);

        return op switch
        {
            "EX" => numeric ? a == b : string.Equals(actual, value, StringComparison.OrdinalIgnoreCase),
            "XEX" => !(numeric ? a == b : string.Equals(actual, value, StringComparison.OrdinalIgnoreCase)),
            "CT" => actual.Contains(value, StringComparison.OrdinalIgnoreCase),
            "XCT" => !actual.Contains(value, StringComparison.OrdinalIgnoreCase),
            "SW" => actual.StartsWith(value, StringComparison.OrdinalIgnoreCase),
            "HAS" => node is JsonArray list && list.Any(i => Text(i) == value),
            "XHAS" => node is not JsonArray list2 || list2.All(i => Text(i) != value),
            "GT" or "AF" => actual.Length > 0 && order > 0,
            "GTE" or "OAF" => actual.Length > 0 && order >= 0,
            "LT" or "BF" => actual.Length > 0 && order < 0,
            "LTE" or "OBF" => actual.Length > 0 && order <= 0,
            _ => throw new NotSupportedException(op),
        };
    }
}
