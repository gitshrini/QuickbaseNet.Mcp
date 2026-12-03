using System.Text.Json;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp.Tests;

public class FilterParserTests
{
    private static readonly TableSchema s_schema = new("bqapp", "bqtable", "Projects", 3,
    [
        new(3, "Record ID#", "recordid", false, true, false, null, false),
        new(6, "Name", "text", true, true, false, null, false),
        new(7, "Status", "text-multiple-choice", false, false, false, ["Open", "Closed"], false),
        new(8, "Budget", "currency", false, false, false, null, false),
        new(10, "Due Date", "date", false, false, false, null, false),
        new(14, "Approved", "checkbox", false, false, false, null, false),
        new(15, "Tags", "multitext", false, false, false, null, false),
        new(12, "Salary", "numeric", false, false, false, null, true),
    ]);

    [Fact]
    public void Resolves_labels_case_insensitively_and_fids()
    {
        Assert.Equal(7, s_schema.Resolve("status").Fid);
        Assert.Equal(8, s_schema.Resolve(" Budget ").Fid);
        Assert.Equal(10, s_schema.Resolve("10").Fid);
    }

    [Fact]
    public void Unknown_label_suggests_the_closest_real_labels()
    {
        var ex = Assert.Throws<McpException>(() => s_schema.Resolve("Stauts"));

        Assert.StartsWith("Unknown field 'Stauts' in table Projects. Closest labels: 'Status'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("describe_table", ex.Message, StringComparison.Ordinal);
        Assert.Equal("Due Date", s_schema.Closest("due")[0]);
    }

    [Fact]
    public void Hidden_fields_look_like_unknown_fields_and_are_never_suggested()
    {
        var byLabel = Assert.Throws<McpException>(() => s_schema.Resolve("Salary"));
        var byFid = Assert.Throws<McpException>(() => s_schema.Resolve("12"));

        Assert.StartsWith("Unknown field 'Salary'", byLabel.Message, StringComparison.Ordinal);
        Assert.StartsWith("Unknown field '12'", byFid.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Salary", s_schema.Closest("Salry"));
    }

    [Fact]
    public void Builds_all_and_any_with_the_sdk_filter_syntax()
    {
        var all = FilterParser.Build(Filter(FilterMatch.All, ("Status", FilterOperator.EqualTo, "Open"), ("Budget", FilterOperator.GreaterThan, 1000)), null, s_schema);
        var any = FilterParser.Build(Filter(FilterMatch.Any, ("Name", FilterOperator.StartsWith, "Ap"), ("Name", FilterOperator.Contains, "o'brien")), null, s_schema);

        Assert.Equal("{7.EX.'Open'}AND{8.GT.'1000'}", all);
        Assert.Equal(@"{6.SW.'Ap'}OR{6.CT.'o\'brien'}", any);
    }

    [Fact]
    public void Maps_date_and_range_operators()
    {
        var where = FilterParser.Build(Filter(FilterMatch.All,
            ("Due Date", FilterOperator.OnOrAfter, "2026-01-01"),
            ("Due Date", FilterOperator.LessThan, "2026-06-30T15:00:00Z"),
            ("Budget", FilterOperator.InRange, new[] { 100, 500 }),
            ("Tags", FilterOperator.Contains, "nasa"),
            ("Approved", FilterOperator.EqualTo, true),
            ("Name", FilterOperator.IsEmpty, null)), null, s_schema);

        Assert.Equal("{10.OAF.'2026-01-01'}AND{10.BF.'2026-06-30'}AND{8.GTE.'100'}AND{8.LTE.'500'}AND{15.HAS.'nasa'}AND{14.EX.'true'}AND{6.EX.''}", where);
    }

    [Theory]
    [InlineData("Budget", FilterOperator.Contains, "\"10\"", "contains does not work on currency fields. Use one of: equals, not_equals, greater_than, less_than, in_range, is_empty, is_not_empty.")]
    [InlineData("Name", FilterOperator.GreaterThan, "\"B\"", "greater_than does not work on text fields.")]
    [InlineData("Budget", FilterOperator.EqualTo, "\"lots\"", "expected a number, got \"lots\".")]
    [InlineData("Due Date", FilterOperator.OnOrAfter, "\"next week\"", "expected a date as YYYY-MM-DD, got \"next week\".")]
    [InlineData("Approved", FilterOperator.EqualTo, "\"maybe\"", "expected true or false, got \"maybe\".")]
    [InlineData("Approved", FilterOperator.IsEmpty, "null", "a checkbox is never empty.")]
    [InlineData("Budget", FilterOperator.InRange, "[1]", "in_range takes a list of two values, [from, to].")]
    [InlineData("Name", FilterOperator.EqualTo, "null", "a value is required.")]
    public void Rejects_operators_and_values_that_do_not_fit_the_field_type(string field, FilterOperator op, string value, string expected)
    {
        var filter = new FilterInput { Conditions = [new() { Field = field, Operator = op, Value = JsonElement.Parse(value) }] };

        var ex = Assert.Throws<McpException>(() => FilterParser.Build(filter, null, s_schema));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
        Assert.StartsWith("Condition 1 (", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Raw_where_passes_when_every_fid_exists_and_combines_with_structured_filters()
    {
        var where = FilterParser.Build(Filter(FilterMatch.Any, ("Status", FilterOperator.EqualTo, "Open"), ("Status", FilterOperator.EqualTo, "Closed")), "{8.GT.'100'}", s_schema);

        Assert.Equal("({7.EX.'Open'}OR{7.EX.'Closed'})AND({8.GT.'100'})", where);
    }

    [Theory]
    [InlineData("{99.EX.'x'}", "fid 99, which is not a field in table Projects")]
    [InlineData("{12.GT.'0'}", "fid 12, which is not a field in table Projects")]
    [InlineData("{6.ZZ.'x'}", "unknown operator 'ZZ'")]
    [InlineData("{6.EX.'open}", "unclosed quote")]
    [InlineData("{Name.EX.'x'}", "Could not read the where clause")]
    [InlineData("status = open", "has no conditions")]
    public void Raw_where_is_checked(string where, string expected)
    {
        var ex = Assert.Throws<McpException>(() => FilterParser.Build(null, where, s_schema));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Raw_where_ignores_braces_inside_values()
    {
        Assert.Equal("{6.CT.'{weird}'}", FilterParser.Build(null, "{6.CT.'{weird}'}", s_schema));
    }

    [Fact]
    public void No_filter_means_no_where_clause()
    {
        Assert.Null(FilterParser.Build(null, null, s_schema));
        Assert.Null(FilterParser.Build(new FilterInput(), " ", s_schema));
    }

    private static FilterInput Filter(FilterMatch match, params (string Field, FilterOperator Op, object? Value)[] conditions) => new()
    {
        Match = match,
        Conditions = [.. conditions.Select(c => new FilterCondition
        {
            Field = c.Field,
            Operator = c.Op,
            Value = c.Value is null ? null : JsonSerializer.SerializeToElement(c.Value),
        })],
    };
}
