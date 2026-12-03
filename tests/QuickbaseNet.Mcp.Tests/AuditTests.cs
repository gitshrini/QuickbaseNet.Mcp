using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public class AuditTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_call_writes_one_json_line()
    {
        using var harness = new Harness();
        var filter = new FilterInput { Conditions = [new() { Field = "Status", Operator = FilterOperator.EqualTo, Value = JsonElement.Parse("\"Closed\"") }] };

        await harness.Read.QueryRecords(SampleRealm.Projects, ["Name"], filter, cancellationToken: Ct);
        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, filter, cancellationToken: Ct);
        await harness.Write.ApplyDelete(preview["change_id"]!.GetValue<string>(), cancellationToken: Ct);

        var entries = harness.AuditLines.Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        Assert.Equal(["query_records", "preview_delete", "apply_delete"], entries.Select(e => e["tool"]!.GetValue<string>()));
        Assert.All(entries, e =>
        {
            Assert.Equal("tester", e["caller"]!.GetValue<string>());
            Assert.Equal(SampleRealm.AppId, e["app"]!.GetValue<string>());
            Assert.Equal(SampleRealm.Projects, e["table"]!.GetValue<string>());
            Assert.Equal("{7.EX.'Closed'}", e["filter"]!.GetValue<string>());
            Assert.Equal(1, e["rows"]!.GetValue<int>());
            Assert.Equal("ok", e["outcome"]!.GetValue<string>());
            Assert.Equal("2026-12-01T09:00:00+00:00", e["timestamp"]!.GetValue<string>());
        });
        Assert.Equal(preview["change_id"]!.GetValue<string>(), entries[1]["change_id"]!.GetValue<string>());
        Assert.Equal(preview["change_id"]!.GetValue<string>(), entries[2]["change_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Rejected_calls_are_logged_with_the_message()
    {
        using var harness = new Harness();

        await Assert.ThrowsAsync<McpException>(() => harness.Read.DescribeTable(SampleRealm.Payroll, Ct));

        var entry = JsonNode.Parse(harness.AuditLines.Single())!;
        Assert.Equal("rejected", entry["outcome"]!.GetValue<string>());
        Assert.StartsWith("Table 'bqpayroll' is not available.", entry["error"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Field_values_and_tokens_never_reach_the_audit_log()
    {
        using var harness = new Harness();

        await harness.Read.QueryRecords(SampleRealm.Projects, cancellationToken: Ct);
        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects, [new JsonObject { ["Record ID#"] = 4, ["Notes"] = "private remark" }], cancellationToken: Ct);
        await harness.Write.ApplyUpsert(preview["change_id"]!.GetValue<string>(), Ct);

        var log = harness.Audit.ToString();
        Assert.DoesNotContain("Apollo", log, StringComparison.Ordinal);
        Assert.DoesNotContain("private remark", log, StringComparison.Ordinal);
        Assert.DoesNotContain("test-token", log, StringComparison.Ordinal);
    }

    [Fact]
    public void Audit_log_appends_to_a_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "qb-mcp-audit-" + Guid.NewGuid().ToString("N"), "audit.jsonl");
        try
        {
            using (var log = AuditLog.Open(path))
            {
                log.Write(new AuditEntry { Timestamp = DateTimeOffset.UnixEpoch, Caller = "a", Tool = "count_records", Outcome = "ok" });
            }

            using (var log = AuditLog.Open(path))
            {
                log.Write(new AuditEntry { Timestamp = DateTimeOffset.UnixEpoch, Caller = "b", Tool = "count_records", Outcome = "ok" });
            }

            Assert.Equal(
            [
                """{"timestamp":"1970-01-01T00:00:00+00:00","caller":"a","tool":"count_records","outcome":"ok","duration_ms":0}""",
                """{"timestamp":"1970-01-01T00:00:00+00:00","caller":"b","tool":"count_records","outcome":"ok","duration_ms":0}""",
            ], File.ReadAllLines(path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
