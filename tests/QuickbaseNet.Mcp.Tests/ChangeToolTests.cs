using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public class ChangeToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Preview_upsert_shows_updates_and_creates_without_writing()
    {
        using var harness = new Harness();

        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects,
        [
            new JsonObject { ["Record ID#"] = 1, ["status"] = "Closed", ["Budget"] = "1000" },
            new JsonObject { ["Name"] = "Voyager", ["Status"] = "Open", ["Due Date"] = "2027-02-01T00:00:00Z" },
            new JsonObject { ["Record ID#"] = 2, ["Budget"] = 5000 },
        ], cancellationToken: Ct);

        Assert.Equal("1 create, 1 update, 1 unchanged. No problems.", preview["summary"]!.GetValue<string>());
        Assert.Equal("""{"row":1,"action":"update","record_id":1,"fields":{"Status":{"from":"Open","to":"Closed"}}}""", preview["changes"]![0]!.ToJsonString());
        Assert.Equal("""{"row":2,"action":"create","fields":{"Name":"Voyager","Status":"Open","Due Date":"2027-02-01"}}""", preview["changes"]![1]!.ToJsonString());
        Assert.Equal("unchanged", preview["changes"]![2]!["action"]!.GetValue<string>());
        Assert.Matches("^[0-9a-f]{24}$", preview["change_id"]!.GetValue<string>());
        Assert.Equal("2026-12-01 09:05:00Z", preview["expires_at"]!.GetValue<string>());
        Assert.DoesNotContain(harness.Realm.Requests, r => r.Method == HttpMethod.Post && r.Path == "records");
    }

    [Fact]
    public async Task Preview_upsert_reports_problems_and_withholds_the_change_id()
    {
        using var harness = new Harness();

        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects,
        [
            new JsonObject { ["Record ID#"] = 1, ["Stauts"] = "Closed" },
            new JsonObject { ["Record ID#"] = 2, ["Over Budget"] = true, ["Budget"] = "a lot" },
            new JsonObject { ["Status"] = "Open" },
            new JsonObject { ["Record ID#"] = 99, ["Status"] = "Open" },
            new JsonObject { ["Record ID#"] = 3, ["Attachment"] = "file.pdf" },
            new JsonObject { ["Record ID#"] = 3, ["Status"] = "Done-ish" },
        ], cancellationToken: Ct);

        Assert.False(preview.ContainsKey("change_id"));
        Assert.Equal(
        [
            "Row 1: Unknown field 'Stauts' in table Projects. Closest labels: 'Status', 'Tags', 'Spent'. Call describe_table for the full list.",
            "Row 2: Over Budget is calculated by Quickbase and cannot be written.",
            "Row 2: Budget takes a number, got \"a lot\".",
            "Row 5: Attachment is a file field. Use preview_attach_file to add a file to it.",
            "Rows 5 and 6 both have Record ID# 3.",
            "Row 3: creates a record but leaves required field Name empty.",
            "Row 4: no record has Record ID# 99. Leave Record ID# out to create a new record.",
        ], preview["problems"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal(["Row 6: 'Done-ish' is not one of the choices for Status (Open, Closed, On Hold). Quickbase may reject it or add it as a new choice."],
            preview["warnings"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    [Fact]
    public async Task Apply_upsert_writes_once()
    {
        using var harness = new Harness();
        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects,
        [
            new JsonObject { ["Record ID#"] = 1, ["Status"] = "Closed", ["Notes"] = null },
            new JsonObject { ["Name"] = "Voyager", ["Budget"] = 42 },
        ], cancellationToken: Ct);
        var changeId = preview["change_id"]!.GetValue<string>();

        var applied = await harness.Write.ApplyUpsert(changeId, Ct);

        Assert.Equal("Created 1, updated 1, unchanged 0.", applied["summary"]!.GetValue<string>());
        Assert.Equal("[6]", applied["created_record_ids"]!.ToJsonString());
        Assert.Equal("Closed", Where.Text(harness.Realm.Records[SampleRealm.Projects][0][7]));
        Assert.Null(harness.Realm.Records[SampleRealm.Projects][0][11]);

        var again = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyUpsert(changeId, Ct));
        Assert.Equal($"change_id {changeId} was already applied. Run preview_upsert again to make a new one.", again.Message);
    }

    [Fact]
    public async Task Apply_upsert_reports_saved_rows_when_a_later_batch_fails()
    {
        using var harness = new Harness(new() { ["QB_MAX_ROWS"] = "1500" });
        var rows = Enumerable.Range(1, 1200).Select(i => new JsonObject { ["Name"] = $"Bulk {i}" }).ToArray();
        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects, rows, cancellationToken: Ct);
        harness.Realm.FailUpsertsAfter = 1;

        var applied = await harness.Write.ApplyUpsert(preview["change_id"]!.GetValue<string>(), Ct);

        Assert.Equal(
            "Saved rows 1-1000 of 1200 (created 1000, updated 0, unchanged 0). Rows 1001-1200 failed: Quickbase returned 400: Bad Request. Rejected by the test. "
                + "Rows 1001-1200 were not saved. Run preview_upsert again with rows 1001-1200 to finish.",
            applied["summary"]!.GetValue<string>());
        Assert.Equal(1000, applied["created_record_ids"]!.AsArray().Count);
        Assert.Equal("""{"from":1001,"to":1200,"outcome_unknown":false}""", applied["failed_rows"]!.ToJsonString());
        Assert.Contains("\"outcome\":\"partial\"", harness.AuditLines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Change_ids_expire_after_five_minutes()
    {
        using var harness = new Harness();
        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, where: "{7.EX.'Closed'}", cancellationToken: Ct);
        var changeId = preview["change_id"]!.GetValue<string>();

        harness.Time.Advance(TimeSpan.FromMinutes(5));
        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyDelete(changeId, cancellationToken: Ct));

        Assert.Equal($"change_id {changeId} expired at 2026-12-01 09:05:00Z. Run preview_delete again to get a new one.", ex.Message);
        Assert.Equal(5, harness.Realm.Records[SampleRealm.Projects].Count);
    }

    [Fact]
    public async Task Change_ids_are_bound_to_their_caller_and_kind()
    {
        using var harness = new Harness();
        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, where: "{7.EX.'Closed'}", cancellationToken: Ct);
        var changeId = preview["change_id"]!.GetValue<string>();

        var wrongKind = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyUpsert(changeId, Ct));
        harness.Caller.Id = "someone-else";
        var wrongCaller = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyDelete(changeId, cancellationToken: Ct));
        var unknown = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyDelete("not-a-real-id", cancellationToken: Ct));

        Assert.Equal($"change_id {changeId} is for a delete. Call apply_delete with it.", wrongKind.Message);
        Assert.Equal($"change_id {changeId} is unknown or expired. Run preview_delete again to get a new one.", wrongCaller.Message);
        Assert.Equal("change_id not-a-real-id is unknown or expired. Run preview_delete again to get a new one.", unknown.Message);

        harness.Caller.Id = "tester";
        var applied = await harness.Write.ApplyDelete(changeId, cancellationToken: Ct);
        Assert.Equal(1, applied["deleted"]!.GetValue<int>());
    }

    [Fact]
    public async Task Preview_delete_requires_a_filter_and_shows_a_sample()
    {
        using var harness = new Harness();

        var noFilter = await Assert.ThrowsAsync<McpException>(() => harness.Write.PreviewDelete(SampleRealm.Projects, cancellationToken: Ct));
        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, Open(), cancellationToken: Ct);

        Assert.Equal("A filter is required. This server never deletes every record in a table.", noFilter.Message);
        Assert.Equal("3 records would be deleted from Projects. Showing 3.", preview["summary"]!.GetValue<string>());
        Assert.Equal(3, preview["total_matching"]!.GetValue<int>());
        Assert.Equal(3, preview["sample"]!.AsArray().Count);
        Assert.Equal(5, harness.Realm.Records[SampleRealm.Projects].Count);
    }

    [Fact]
    public async Task Delete_row_cap_is_enforced_at_preview_and_apply()
    {
        using var harness = new Harness(new() { ["QB_MAX_ROWS"] = "3" });

        var tooMany = await harness.Write.PreviewDelete(SampleRealm.Projects, where: "{3.GT.'0'}", cancellationToken: Ct);
        Assert.Equal("5 records match, more than the limit of 3 per delete. Narrow the filter.", tooMany["summary"]!.GetValue<string>());
        Assert.False(tooMany.ContainsKey("change_id"));

        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, Open(), cancellationToken: Ct);
        harness.Realm.Records[SampleRealm.Projects].Add(new() { [3] = 6, [6] = "Voyager", [7] = "Open" });
        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyDelete(preview["change_id"]!.GetValue<string>(), cancellationToken: Ct));

        Assert.Equal("Refusing to delete 4 records. The limit is 3 per call.", ex.Message);
        Assert.Equal(6, harness.Realm.Records[SampleRealm.Projects].Count);
    }

    [Fact]
    public async Task Apply_delete_refuses_when_matches_changed_since_preview()
    {
        using var harness = new Harness();
        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, Open(), cancellationToken: Ct);
        harness.Realm.Records[SampleRealm.Projects].Add(new() { [3] = 6, [6] = "Voyager", [7] = "Open" });

        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyDelete(preview["change_id"]!.GetValue<string>(), cancellationToken: Ct));

        Assert.Equal("4 records match now but 3 matched at preview. Nothing was deleted. Run preview_delete again.", ex.Message);
        Assert.DoesNotContain(harness.Realm.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Apply_delete_deletes_the_previewed_records()
    {
        using var harness = new Harness();
        var preview = await harness.Write.PreviewDelete(SampleRealm.Projects, Open(), cancellationToken: Ct);

        var applied = await harness.Write.ApplyDelete(preview["change_id"]!.GetValue<string>(), cancellationToken: Ct);

        Assert.Equal("""{"summary":"Deleted 3 records from Projects.","deleted":3}""", applied.ToJsonString());
        Assert.Equal(["Mercury", "Artemis"], harness.Realm.Records[SampleRealm.Projects].Select(r => Where.Text(r[6])));
    }

    private static FilterInput Open() => new()
    {
        Conditions = [new() { Field = "Status", Operator = FilterOperator.EqualTo, Value = JsonElement.Parse("\"Open\"") }],
    };
}
