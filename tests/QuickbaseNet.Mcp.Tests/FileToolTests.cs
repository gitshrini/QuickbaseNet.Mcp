using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public class FileToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_file_returns_text_files_as_text()
    {
        using var harness = new Harness();

        var file = await harness.Read.GetFile(SampleRealm.Projects, 1, "Attachment", cancellationToken: Ct);

        Assert.Equal("""{"file_name":"plan.txt","version":1,"versions":1,"size":"34 bytes","text":"Phase 1: site survey\nPhase 2: pour"}""", file.ToJsonString());
    }

    [Fact]
    public async Task Get_file_returns_binary_files_as_base64_and_reads_older_versions()
    {
        using var harness = new Harness();
        byte[] image = [0x89, 0x50, 0x4E, 0x47, 0x00, 0x01];
        harness.Realm.Records[SampleRealm.Projects][0][17] = harness.Realm.AddFile(SampleRealm.Projects, 1, 17, "site.png", image);

        var latest = await harness.Read.GetFile(SampleRealm.Projects, 1, "17", cancellationToken: Ct);
        var first = await harness.Read.GetFile(SampleRealm.Projects, 1, "Attachment", version: 1, cancellationToken: Ct);

        Assert.Equal("site.png", latest["file_name"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(image), latest["content_base64"]!.GetValue<string>());
        Assert.Equal(2, latest["versions"]!.GetValue<int>());
        Assert.Equal("plan.txt", first["file_name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Get_file_explains_empty_fields_missing_records_and_wrong_fields()
    {
        using var harness = new Harness();

        var empty = await Assert.ThrowsAsync<McpException>(() => harness.Read.GetFile(SampleRealm.Projects, 2, "Attachment", cancellationToken: Ct));
        var missing = await Assert.ThrowsAsync<McpException>(() => harness.Read.GetFile(SampleRealm.Projects, 99, "Attachment", cancellationToken: Ct));
        var notFile = await Assert.ThrowsAsync<McpException>(() => harness.Read.GetFile(SampleRealm.Projects, 1, "Name", cancellationToken: Ct));
        var noVersion = await Assert.ThrowsAsync<McpException>(() => harness.Read.GetFile(SampleRealm.Projects, 1, "Attachment", version: 4, cancellationToken: Ct));

        Assert.Equal("Attachment on record 2 is empty.", empty.Message);
        Assert.Equal("No record has Record ID# 99 in Projects.", missing.Message);
        Assert.Equal("Name is a text field, not a file field.", notFile.Message);
        Assert.Equal("Attachment on record 1 has no version 4.", noVersion.Message);
    }

    [Fact]
    public async Task Get_file_refuses_files_over_the_limit()
    {
        using var harness = new Harness();
        harness.Realm.Records[SampleRealm.Projects][1][17] = harness.Realm.AddFile(SampleRealm.Projects, 2, 17, "big.bin", new byte[FileContent.MaxBytes + 1]);

        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Read.GetFile(SampleRealm.Projects, 2, "Attachment", cancellationToken: Ct));

        Assert.Equal("The file is over 1 MB, the most get_file returns.", ex.Message);
    }

    [Fact]
    public async Task Attach_file_previews_then_adds_a_version_once()
    {
        using var harness = new Harness();

        var preview = await harness.Write.PreviewAttachFile(SampleRealm.Projects, 1, "Attachment", "notes.csv", text: "a,b\n1,2\n", cancellationToken: Ct);

        Assert.Equal("Would attach notes.csv (8 bytes) to Attachment on record 1 as version 2. The current file, plan.txt, stays as version 1.", preview["summary"]!.GetValue<string>());
        Assert.Single(harness.Realm.Files[(SampleRealm.Projects, 1, 17)]);

        var changeId = preview["change_id"]!.GetValue<string>();
        var applied = await harness.Write.ApplyAttachFile(changeId, Ct);

        Assert.Equal("Attached notes.csv to record 1 as version 2.", applied["summary"]!.GetValue<string>());
        Assert.Equal("a,b\n1,2\n", Encoding.UTF8.GetString(harness.Realm.Files[(SampleRealm.Projects, 1, 17)][1].Data));
        var again = await Assert.ThrowsAsync<McpException>(() => harness.Write.ApplyAttachFile(changeId, Ct));
        Assert.Equal($"change_id {changeId} was already applied. Run preview_attach_file again to make a new one.", again.Message);
    }

    [Fact]
    public async Task Attach_file_accepts_base64_for_an_empty_field()
    {
        using var harness = new Harness();
        byte[] pdf = [0x25, 0x50, 0x44, 0x46, 0x00];

        var preview = await harness.Write.PreviewAttachFile(SampleRealm.Projects, 3, "Attachment", "quote.pdf", contentBase64: Convert.ToBase64String(pdf), cancellationToken: Ct);
        await harness.Write.ApplyAttachFile(preview["change_id"]!.GetValue<string>(), Ct);

        Assert.Equal("Would attach quote.pdf (5 bytes) to Attachment on record 3. The field is empty now.", preview["summary"]!.GetValue<string>());
        Assert.Equal(pdf, harness.Realm.Files[(SampleRealm.Projects, 3, 17)][0].Data);
    }

    [Theory]
    [InlineData("a.txt", "x", "x", "Pass exactly one of text and content_base64.")]
    [InlineData("a.txt", null, null, "Pass exactly one of text and content_base64.")]
    [InlineData("a.bin", null, "not base64!", "content_base64 is not valid base64.")]
    [InlineData("../a.txt", "x", null, "fileName must be a plain file name such as report.csv.")]
    public async Task Attach_file_rejects_bad_input(string fileName, string? text, string? base64, string message)
    {
        using var harness = new Harness();

        var ex = await Assert.ThrowsAsync<McpException>(() => harness.Write.PreviewAttachFile(SampleRealm.Projects, 1, "Attachment", fileName, text, base64, Ct));

        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public async Task Attach_file_refuses_files_over_the_limit_and_hidden_fields()
    {
        using var harness = new Harness();

        var big = await Assert.ThrowsAsync<McpException>(() => harness.Write.PreviewAttachFile(SampleRealm.Projects, 1, "Attachment", "big.txt", new string('x', FileContent.MaxBytes + 1), cancellationToken: Ct));
        var hidden = await Assert.ThrowsAsync<McpException>(() => harness.Write.PreviewAttachFile(SampleRealm.Projects, 1, "SSN", "a.txt", "x", cancellationToken: Ct));

        Assert.Equal("The file is over 1 MB, the most this server attaches.", big.Message);
        Assert.StartsWith("Unknown field 'SSN'", hidden.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upsert_points_file_fields_at_the_attach_tool()
    {
        using var harness = new Harness();

        var preview = await harness.Write.PreviewUpsert(SampleRealm.Projects, [new JsonObject { ["Record ID#"] = 1, ["Attachment"] = "x" }], cancellationToken: Ct);

        Assert.Equal(["Row 1: Attachment is a file field. Use preview_attach_file to add a file to it."], preview["problems"]!.AsArray().Select(p => p!.GetValue<string>()));
    }
}
