using System.Text.Json;
using System.Text.Json.Nodes;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public class ReadToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_app_defaults_to_the_only_allowed_app()
    {
        using var harness = new Harness();

        var app = await harness.Read.GetApp(cancellationToken: Ct);

        Assert.Equal("Project Tracker", app["name"]!.GetValue<string>());
        Assert.Equal("(UTC-05:00) Eastern Time (US & Canada)", app["time_zone"]!.GetValue<string>());
        Assert.Equal(["Projects", "Tasks"], app["tables"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Describe_table_lists_fields_with_choices()
    {
        using var harness = new Harness();

        var table = await harness.Read.DescribeTable(SampleRealm.Projects, Ct);
        var status = table["fields"]!.AsArray().Single(f => f!["label"]!.GetValue<string>() == "Status")!;
        var overBudget = table["fields"]!.AsArray().Single(f => f!["label"]!.GetValue<string>() == "Over Budget")!;

        Assert.Equal("""["Open","Closed","On Hold"]""", status["choices"]!.ToJsonString());
        Assert.True(overBudget["read_only"]!.GetValue<bool>());
        Assert.Equal("Record ID#", table["key_field"]!.GetValue<string>());
    }

    [Fact]
    public async Task Schema_is_cached_between_calls()
    {
        using var harness = new Harness();

        await harness.Read.DescribeTable(SampleRealm.Projects, Ct);
        await harness.Read.CountRecords(SampleRealm.Projects, cancellationToken: Ct);
        await harness.Read.DescribeTable(SampleRealm.Projects, Ct);

        Assert.Single(harness.Realm.Requests, r => r.Path.StartsWith("fields", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Query_returns_labels_summary_and_next_skip()
    {
        using var harness = new Harness();
        var filter = new FilterInput
        {
            Conditions = [new() { Field = "status", Operator = FilterOperator.EqualTo, Value = JsonElement.Parse("\"Open\"") }],
        };

        var page = await harness.Read.QueryRecords(SampleRealm.Projects, ["Name", "Budget"], filter, sort: [new() { Field = "Name" }], limit: 2, cancellationToken: Ct);

        Assert.Equal("Returned 2 of 3 records.", page["summary"]!.GetValue<string>());
        Assert.Equal(2, page["next_skip"]!.GetValue<int>());
        Assert.Equal("""[{"Name":"Apollo","Budget":1000},{"Name":"Gemini","Budget":5000}]""", page["records"]!.ToJsonString());
        Assert.Contains("\"where\":\"{7.EX.\\u0027Open\\u0027}\"", harness.Realm.RequestsTo("records/query").Last(), StringComparison.Ordinal);

        var last = await harness.Read.QueryRecords(SampleRealm.Projects, ["Name"], filter, sort: [new() { Field = "Name" }], limit: 2, skip: 2, cancellationToken: Ct);

        Assert.Equal("Returned 1 of 3 records.", last["summary"]!.GetValue<string>());
        Assert.False(last.ContainsKey("next_skip"));
    }

    [Fact]
    public async Task Limit_is_capped_by_max_rows()
    {
        using var harness = new Harness(new() { ["QB_MAX_ROWS"] = "2" });

        var page = await harness.Read.QueryRecords(SampleRealm.Projects, ["Name"], limit: 500, cancellationToken: Ct);

        Assert.Equal(2, page["records"]!.AsArray().Count);
        Assert.Equal("Returned 2 of 5 records. Limit capped at 2 by the server.", page["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task Long_text_is_trimmed_in_query_results()
    {
        using var harness = new Harness();

        var page = await harness.Read.QueryRecords(SampleRealm.Projects, ["Name", "Notes"], where: "{6.EX.'Gemini'}", cancellationToken: Ct);
        var row = page["records"]![0]!;

        Assert.Equal(500, row["Notes"]!.GetValue<string>().Length);
        Assert.Equal("""["Notes"]""", row["_truncated"]!.ToJsonString());
    }

    [Fact]
    public async Task Count_returns_total_records_only()
    {
        using var harness = new Harness();
        var filter = new FilterInput
        {
            Conditions = [new() { Field = "Spent", Operator = FilterOperator.GreaterThan, Value = JsonElement.Parse("1400") }],
        };

        var count = await harness.Read.CountRecords(SampleRealm.Projects, filter, cancellationToken: Ct);

        Assert.Equal("""{"totalRecords":3}""", count.ToJsonString());
    }

    [Fact]
    public async Task Run_report_pages_through_report_rows()
    {
        using var harness = new Harness();

        var page = await harness.Read.RunReport(SampleRealm.Projects, "11", limit: 2, cancellationToken: Ct);

        Assert.Equal("Returned 2 of 3 records.", page["summary"]!.GetValue<string>());
        Assert.Equal(2, page["next_skip"]!.GetValue<int>());
        Assert.Equal("""{"Record ID#":1,"Name":"Apollo","Status":"Open"}""", page["records"]![0]!.ToJsonString());
    }

    [Fact]
    public async Task Unknown_label_in_query_lists_suggestions()
    {
        using var harness = new Harness();

        var ex = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => harness.Read.QueryRecords(SampleRealm.Projects, ["Budjet"], cancellationToken: Ct));

        Assert.StartsWith("Unknown field 'Budjet' in table Projects. Closest labels: 'Budget'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Default_columns_skip_hidden_fields_on_the_wire()
    {
        using var harness = new Harness();

        await harness.Read.QueryRecords(SampleRealm.Projects, cancellationToken: Ct);
        var select = JsonNode.Parse(harness.Realm.RequestsTo("records/query").Last())!["select"]!.AsArray().Select(n => n!.GetValue<int>());

        Assert.Equal([3, 6, 7, 8, 9, 10, 11], select);
    }
}
