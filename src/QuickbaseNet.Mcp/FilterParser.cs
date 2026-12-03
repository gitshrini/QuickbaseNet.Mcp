using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

/// <summary>Turns structured filters into Quickbase query strings and checks raw ones.</summary>
public static partial class FilterParser
{
    private static readonly HashSet<string> s_rawOperators = new(StringComparer.Ordinal)
    {
        "EX", "XEX", "CT", "XCT", "SW", "XSW", "HAS", "XHAS", "LT", "LTE", "GT", "GTE",
        "BF", "OBF", "AF", "OAF", "IR", "XIR", "TV", "XTV",
    };

    /// <summary>Builds the where clause for a structured filter, a raw where clause or both.</summary>
    /// <returns>Null when neither matches anything specific, which means every record.</returns>
    /// <exception cref="McpException">A field is unknown, an operator does not fit the field type or a value is malformed.</exception>
    public static string? Build(FilterInput? filter, string? where, TableSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        var parts = new List<Filter>();

        if (filter is { Conditions.Count: > 0 })
        {
            var conditions = filter.Conditions.Select((c, i) => Condition(c, i + 1, schema)).ToArray();
            parts.Add(filter.Match == FilterMatch.Any ? Filter.Any(conditions) : Filter.All(conditions));
        }

        if (!string.IsNullOrWhiteSpace(where))
        {
            CheckRaw(where, schema);
            parts.Add(Filter.Raw(where.Trim()));
        }

        return parts.Count == 0 ? null : Filter.All([.. parts]).ToString();
    }

    /// <summary>Resolves sort keys to fids.</summary>
    public static IReadOnlyList<Sort>? Sorts(IReadOnlyList<SortInput>? sort, TableSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return sort is null or { Count: 0 }
            ? null
            : [.. sort.Select(s => new Sort(schema.Resolve(s.Field).Fid, s.Order == SortDirection.Desc ? SortOrder.Descending : SortOrder.Ascending))];
    }

    /// <summary>Checks that every condition in a raw where clause names a visible field and a known operator.</summary>
    /// <exception cref="McpException">The clause references an unknown field or cannot be read.</exception>
    public static void CheckRaw(string where, TableSchema schema)
    {
        ArgumentNullException.ThrowIfNull(where);
        ArgumentNullException.ThrowIfNull(schema);
        var inQuote = false;
        var found = 0;

        for (var i = 0; i < where.Length; i++)
        {
            var c = where[i];
            if (inQuote)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '\'')
                {
                    inQuote = false;
                }

                continue;
            }

            if (c == '\'')
            {
                inQuote = true;
            }
            else if (c == '{')
            {
                var match = RawCondition().Match(where, i);
                if (!match.Success || match.Index != i)
                {
                    throw new McpException($"Could not read the where clause near '{Excerpt(where, i)}'. Each condition looks like {{fid.OP.'value'}}.");
                }

                var fid = int.Parse(match.Groups["fid"].ValueSpan, CultureInfo.InvariantCulture);
                if (schema.Find(fid) is null)
                {
                    throw new McpException($"The where clause uses fid {fid}, which is not a field in table {schema.Name}. Call describe_table for valid fids.");
                }

                var op = match.Groups["op"].Value.ToUpperInvariant();
                if (!s_rawOperators.Contains(op))
                {
                    throw new McpException($"The where clause uses unknown operator '{op}'.");
                }

                found++;
            }
        }

        if (inQuote)
        {
            throw new McpException("The where clause has an unclosed quote.");
        }

        if (found == 0)
        {
            throw new McpException("The where clause has no conditions. Each condition looks like {fid.OP.'value'}.");
        }
    }

    private static Filter Condition(FilterCondition condition, int number, TableSchema schema)
    {
        var field = schema.Resolve(condition.Field);
        var on = Filter.Fid(field.Fid);
        var kind = field.Kind;
        var name = $"Condition {number} ({field.Label} {OperatorName(condition.Operator)})";

        if (condition.Operator is FilterOperator.IsEmpty or FilterOperator.IsNotEmpty)
        {
            if (kind == FieldKind.Checkbox)
            {
                throw new McpException($"{name}: a checkbox is never empty. Use equals with true or false.");
            }

            return condition.Operator == FilterOperator.IsEmpty ? on.IsBlank() : on.IsNotBlank();
        }

        var value = condition.Value is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } v
            ? v
            : throw new McpException($"{name}: a value is required.");

        return (condition.Operator, kind) switch
        {
            (FilterOperator.EqualTo, FieldKind.List) => on.Has(Text(value, name)),
            (FilterOperator.NotEqualTo, FieldKind.List) => on.DoesNotHave(Text(value, name)),
            (FilterOperator.EqualTo, _) when kind != FieldKind.Other => on.Is(Scalar(value, field, name)),
            (FilterOperator.NotEqualTo, _) when kind != FieldKind.Other => on.IsNot(Scalar(value, field, name)),
            (FilterOperator.Contains, FieldKind.Text or FieldKind.User) => on.Contains(Text(value, name)),
            (FilterOperator.Contains, FieldKind.List) => on.Has(Text(value, name)),
            (FilterOperator.StartsWith, FieldKind.Text) => on.StartsWith(Text(value, name)),
            (FilterOperator.GreaterThan, FieldKind.Number) => on.Over(Number(value, name)),
            (FilterOperator.LessThan, FieldKind.Number) => on.Under(Number(value, name)),
            (FilterOperator.GreaterThan, FieldKind.Date or FieldKind.DateTime) => on.After(Date(value, name)),
            (FilterOperator.LessThan, FieldKind.Date or FieldKind.DateTime) => on.Before(Date(value, name)),
            (FilterOperator.OnOrAfter, FieldKind.Date or FieldKind.DateTime) => on.OnOrAfter(Date(value, name)),
            (FilterOperator.OnOrBefore, FieldKind.Date or FieldKind.DateTime) => on.OnOrBefore(Date(value, name)),
            (FilterOperator.InRange, FieldKind.Number) => Range(value, name, (from, to) => on.AtLeast(Number(from, name)).And(on.AtMost(Number(to, name)))),
            (FilterOperator.InRange, FieldKind.Date or FieldKind.DateTime) => Range(value, name, (from, to) => on.OnOrAfter(Date(from, name)).And(on.OnOrBefore(Date(to, name)))),
            _ => throw new McpException($"{name}: {OperatorName(condition.Operator)} does not work on {field.Type} fields. Use one of: {string.Join(", ", Allowed(kind))}."),
        };
    }

    private static Filter Range(JsonElement value, string name, Func<JsonElement, JsonElement, Filter> build) =>
        value is { ValueKind: JsonValueKind.Array } && value.GetArrayLength() == 2
            ? build(value[0], value[1])
            : throw new McpException($"{name}: in_range takes a list of two values, [from, to].");

    private static FieldValue Scalar(JsonElement value, SchemaField field, string name) => field.Kind switch
    {
        FieldKind.Number => Number(value, name),
        FieldKind.Date or FieldKind.DateTime => Date(value, name),
        FieldKind.Checkbox => value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var flag) => flag,
            _ => throw new McpException($"{name}: expected true or false, got {value.GetRawText()}."),
        },
        _ => Text(value, name),
    };

    private static string Text(JsonElement value, string name) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        _ => throw new McpException($"{name}: expected text, got {value.GetRawText()}."),
    };

    private static decimal Number(JsonElement value, string name) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
        JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) => number,
        _ => throw new McpException($"{name}: expected a number, got {value.GetRawText()}."),
    };

    private static DateOnly Date(JsonElement value, string name)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        // Quickbase compares date and date/time fields on the date part, so a full timestamp is cut to its date.
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var stamp))
        {
            return DateOnly.FromDateTime(stamp.UtcDateTime);
        }

        throw new McpException($"{name}: expected a date as YYYY-MM-DD, got {value.GetRawText()}.");
    }

    private static IEnumerable<string> Allowed(FieldKind kind) => (kind switch
    {
        FieldKind.Text => [FilterOperator.EqualTo, FilterOperator.NotEqualTo, FilterOperator.Contains, FilterOperator.StartsWith],
        FieldKind.Number => [FilterOperator.EqualTo, FilterOperator.NotEqualTo, FilterOperator.GreaterThan, FilterOperator.LessThan, FilterOperator.InRange],
        FieldKind.Date or FieldKind.DateTime => [FilterOperator.EqualTo, FilterOperator.NotEqualTo, FilterOperator.GreaterThan, FilterOperator.LessThan, FilterOperator.OnOrAfter, FilterOperator.OnOrBefore, FilterOperator.InRange],
        FieldKind.Checkbox => [FilterOperator.EqualTo, FilterOperator.NotEqualTo],
        FieldKind.List => [FilterOperator.EqualTo, FilterOperator.NotEqualTo, FilterOperator.Contains],
        FieldKind.User => [FilterOperator.EqualTo, FilterOperator.NotEqualTo, FilterOperator.Contains],
        _ => Array.Empty<FilterOperator>(),
    }).Concat(kind == FieldKind.Checkbox ? [] : [FilterOperator.IsEmpty, FilterOperator.IsNotEmpty]).Select(OperatorName);

    internal static string OperatorName(FilterOperator op) => op switch
    {
        FilterOperator.EqualTo => "equals",
        FilterOperator.NotEqualTo => "not_equals",
        FilterOperator.Contains => "contains",
        FilterOperator.StartsWith => "starts_with",
        FilterOperator.GreaterThan => "greater_than",
        FilterOperator.LessThan => "less_than",
        FilterOperator.OnOrAfter => "on_or_after",
        FilterOperator.OnOrBefore => "on_or_before",
        FilterOperator.InRange => "in_range",
        FilterOperator.IsEmpty => "is_empty",
        _ => "is_not_empty",
    };

    private static string Excerpt(string text, int at) => text.Substring(at, Math.Min(30, text.Length - at));

    [GeneratedRegex(@"\{\s*'?(?<fid>\d+)'?\s*\.\s*(?<op>[A-Za-z]+)\s*\.")]
    private static partial Regex RawCondition();
}
