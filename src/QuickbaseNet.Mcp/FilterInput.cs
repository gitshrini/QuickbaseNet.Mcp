using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickbaseNet.Mcp;

/// <summary>Structured filter sent by the model instead of Quickbase query syntax.</summary>
public sealed record FilterInput
{
    /// <summary>How conditions combine.</summary>
    [JsonPropertyName("match")]
    [Description("all: every condition must match (default). any: at least one condition must match.")]
    public FilterMatch Match { get; init; } = FilterMatch.All;

    /// <summary>Conditions to test.</summary>
    [JsonPropertyName("conditions")]
    [Description("Conditions to test. Leave empty to match every record.")]
    public IReadOnlyList<FilterCondition> Conditions { get; init; } = [];
}

/// <summary>How the conditions of a filter combine.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FilterMatch>))]
public enum FilterMatch
{
    /// <summary>Every condition must match.</summary>
    [JsonStringEnumMemberName("all")]
    All,

    /// <summary>At least one condition must match.</summary>
    [JsonStringEnumMemberName("any")]
    Any,
}

/// <summary>One condition of a filter.</summary>
public sealed record FilterCondition
{
    /// <summary>Field label or fid.</summary>
    [JsonPropertyName("field")]
    [Description("Field label as shown by describe_table, or its fid.")]
    public required string Field { get; init; }

    /// <summary>Comparison to apply.</summary>
    [JsonPropertyName("operator")]
    [Description("Comparison. Text: equals, not_equals, contains, starts_with. Numbers: equals, not_equals, greater_than, less_than, in_range. Dates: equals, not_equals, greater_than (after), less_than (before), on_or_after, on_or_before, in_range. Checkbox: equals, not_equals. Any field: is_empty, is_not_empty.")]
    public required FilterOperator Operator { get; init; }

    /// <summary>Value to compare with.</summary>
    [JsonPropertyName("value")]
    [Description("Value to compare with. Dates use YYYY-MM-DD. in_range takes [from, to] and includes both ends. Leave out for is_empty and is_not_empty.")]
    public JsonElement? Value { get; init; }
}

/// <summary>Comparisons the model can ask for.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FilterOperator>))]
public enum FilterOperator
{
    /// <summary>Equal to.</summary>
    [JsonStringEnumMemberName("equals")]
    EqualTo,

    /// <summary>Not equal to.</summary>
    [JsonStringEnumMemberName("not_equals")]
    NotEqualTo,

    /// <summary>Contains the text, or has the item for multi-select and user fields.</summary>
    [JsonStringEnumMemberName("contains")]
    Contains,

    /// <summary>Starts with the text.</summary>
    [JsonStringEnumMemberName("starts_with")]
    StartsWith,

    /// <summary>Greater than, or after for dates.</summary>
    [JsonStringEnumMemberName("greater_than")]
    GreaterThan,

    /// <summary>Less than, or before for dates.</summary>
    [JsonStringEnumMemberName("less_than")]
    LessThan,

    /// <summary>Date on or after.</summary>
    [JsonStringEnumMemberName("on_or_after")]
    OnOrAfter,

    /// <summary>Date on or before.</summary>
    [JsonStringEnumMemberName("on_or_before")]
    OnOrBefore,

    /// <summary>Between two values, both included.</summary>
    [JsonStringEnumMemberName("in_range")]
    InRange,

    /// <summary>Has no value.</summary>
    [JsonStringEnumMemberName("is_empty")]
    IsEmpty,

    /// <summary>Has any value.</summary>
    [JsonStringEnumMemberName("is_not_empty")]
    IsNotEmpty,
}

/// <summary>One sort key.</summary>
public sealed record SortInput
{
    /// <summary>Field label or fid.</summary>
    [JsonPropertyName("field")]
    [Description("Field label or fid to sort on.")]
    public required string Field { get; init; }

    /// <summary>Direction.</summary>
    [JsonPropertyName("order")]
    [Description("asc (default) or desc.")]
    public SortDirection Order { get; init; } = SortDirection.Asc;
}

/// <summary>Sort direction.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SortDirection>))]
public enum SortDirection
{
    /// <summary>Smallest first.</summary>
    [JsonStringEnumMemberName("asc")]
    Asc,

    /// <summary>Largest first.</summary>
    [JsonStringEnumMemberName("desc")]
    Desc,
}
