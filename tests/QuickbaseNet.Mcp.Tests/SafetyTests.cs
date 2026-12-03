using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public class SafetyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hidden_fields_never_appear_in_any_output()
    {
        using var harness = new Harness();
        var outputs = new List<JsonNode>
        {
            await harness.Read.GetApp(cancellationToken: Ct),
            await harness.Read.ListTables(cancellationToken: Ct),
            await harness.Read.DescribeTable(SampleRealm.Projects, Ct),
            await harness.Read.QueryRecords(SampleRealm.Projects, cancellationToken: Ct),
            await harness.Read.QueryRecords(SampleRealm.Projects, ["Name", "Notes", "Owner", "Tags"], cancellationToken: Ct),
            await harness.Read.RunReport(SampleRealm.Projects, "11", cancellationToken: Ct),
            await harness.Write.PreviewDelete(SampleRealm.Projects, where: "{7.EX.'Closed'}", cancellationToken: Ct),
            await harness.Write.PreviewUpsert(SampleRealm.Projects, [new JsonObject { ["Record ID#"] = 1, ["Budget"] = 1100 }], cancellationToken: Ct),
        };

        var everything = string.Join("\n", outputs.Select(o => o.ToJsonString())) + string.Join("\n", harness.AuditLines);

        Assert.DoesNotContain("Salary", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("SSN", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleRealm.SecretSsn, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleRealm.SecretSalary.ToString(System.Globalization.CultureInfo.InvariantCulture), everything, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Salary")]
    [InlineData("12")]
    [InlineData("SSN")]
    public async Task Hidden_fields_cannot_be_selected_filtered_or_written(string field)
    {
        using var harness = new Harness();
        var filter = new FilterInput { Conditions = [new() { Field = field, Operator = FilterOperator.IsNotEmpty }] };

        await Assert.ThrowsAsync<McpException>(() => harness.Read.QueryRecords(SampleRealm.Projects, [field], cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => harness.Read.CountRecords(SampleRealm.Projects, filter, cancellationToken: Ct));
        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects, [new JsonObject { ["Record ID#"] = 1, [field] = 1 }], cancellationToken: Ct);

        Assert.False(preview.ContainsKey("change_id"));
        Assert.Contains($"Unknown field '{field}'", preview["problems"]![0]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hidden_fid_in_a_raw_where_is_rejected()
    {
        using var harness = new Harness();

        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Read.CountRecords(SampleRealm.Projects, where: "{13.EX.'123-45-6789'}", cancellationToken: Ct));

        Assert.Contains("fid 13, which is not a field", ex.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Realm.RequestsTo("records/query"));
    }

    [Fact]
    public async Task Apps_outside_the_allowlist_are_refused()
    {
        using var harness = new Harness();

        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Read.GetApp(SampleRealm.OtherAppId, Ct));

        Assert.Equal($"App '{SampleRealm.OtherAppId}' is not available. Allowed apps: {SampleRealm.AppId}.", ex.Message);
        Assert.DoesNotContain(harness.Realm.Requests, r => r.Path.Contains(SampleRealm.OtherAppId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tables_outside_allowed_apps_are_refused_on_every_tool()
    {
        using var harness = new Harness();
        var expected = $"Table '{SampleRealm.Payroll}' is not available. Call list_tables to see the tables you can use.";

        Assert.Equal(expected, (await Assert.ThrowsAsync<McpException>(() => harness.Read.DescribeTable(SampleRealm.Payroll, Ct))).Message);
        Assert.Equal(expected, (await Assert.ThrowsAsync<McpException>(() => harness.Read.QueryRecords(SampleRealm.Payroll, cancellationToken: Ct))).Message);
        Assert.Equal(expected, (await Assert.ThrowsAsync<McpException>(() => harness.Read.CountRecords(SampleRealm.Payroll, cancellationToken: Ct))).Message);
        Assert.Equal(expected, (await Assert.ThrowsAsync<McpException>(() => harness.Read.RunReport(SampleRealm.Payroll, "1", cancellationToken: Ct))).Message);
        Assert.Equal(expected, (await Assert.ThrowsAsync<McpException>(() => harness.Write.PreviewDelete(SampleRealm.Payroll, where: "{3.GT.'0'}", cancellationToken: Ct))).Message);
        Assert.Empty(harness.Realm.RequestsTo("records"));
    }

    [Fact]
    public async Task Allowed_tables_narrow_the_allowed_apps()
    {
        using var harness = new Harness(new() { ["QB_ALLOWED_TABLES"] = SampleRealm.Tasks });

        var tables = await harness.Read.ListTables(cancellationToken: Ct);

        Assert.Equal("""[{"table_id":"bqtasks01","name":"Tasks","description":"Work items"}]""", tables["tables"]!.ToJsonString());
        await Assert.ThrowsAsync<McpException>(() => harness.Read.DescribeTable(SampleRealm.Projects, Ct));
        Assert.Equal(3, (await harness.Read.CountRecords(SampleRealm.Tasks, cancellationToken: Ct))["totalRecords"]!.GetValue<int>());
    }

    [Fact]
    public async Task Quickbase_errors_reach_the_model_without_the_raw_body()
    {
        using var harness = new Harness();

        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Read.RunReport(SampleRealm.Projects, "404", cancellationToken: Ct));

        Assert.StartsWith("Quickbase could not find that app, table, report or record.", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("{", ex.Message, StringComparison.Ordinal);
        Assert.Contains("\"outcome\":\"error\"", harness.AuditLines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Filters_on_unknown_labels_fail_before_calling_quickbase()
    {
        using var harness = new Harness();
        var filter = new FilterInput { Conditions = [new() { Field = "Stauts", Operator = FilterOperator.EqualTo, Value = JsonElement.Parse("\"Open\"") }] };

        await Assert.ThrowsAsync<McpException>(() => harness.Read.CountRecords(SampleRealm.Projects, filter, cancellationToken: Ct));

        Assert.Empty(harness.Realm.RequestsTo("records"));
    }
}
