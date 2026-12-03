using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuickbaseNet.Mcp.Tests;

public class RecordShaperTests
{
    private static readonly TableSchema s_schema = new("bqapp", "bqtable", "Projects", 3,
    [
        new(3, "Record ID#", "recordid", false, true, false, null, false),
        new(6, "Name", "text", true, true, false, null, false),
        new(10, "Due Date", "date", false, false, false, null, false),
        new(2, "Date Modified", "timestamp", false, false, true, null, false),
        new(11, "Notes", "text-multi-line", false, false, false, null, false),
        new(16, "Owner", "user", false, false, false, null, false),
        new(12, "Salary", "numeric", false, false, false, null, true),
    ]);

    [Fact]
    public void Keys_by_label_and_formats_dates_as_iso_8601()
    {
        var row = new RecordShaper(s_schema).Shape(Record("""
            {"3": 7, "6": "Apollo", "10": "2026-01-15", "2": "2026-11-30T10:00:00.000Z", "16": {"id": "1.ab", "email": "pat@example.com", "name": "Pat Lee"}}
            """));

        Assert.Equal("""{"Record ID#":7,"Name":"Apollo","Due Date":"2026-01-15","Date Modified":"2026-11-30T10:00:00Z","Owner":"Pat Lee"}""", row.ToJsonString());
    }

    [Fact]
    public void Trims_long_text_and_flags_it()
    {
        var row = new RecordShaper(s_schema).Shape(Record($$"""{"6": "Apollo", "11": "{{new string('a', 501)}}"}"""));

        Assert.Equal(500, row["Notes"]!.GetValue<string>().Length);
        Assert.Equal("""["Notes"]""", row[RecordShaper.TruncatedKey]!.ToJsonString());
    }

    [Fact]
    public void Text_at_the_limit_is_left_alone()
    {
        var row = new RecordShaper(s_schema).Shape(Record($$"""{"11": "{{new string('a', 500)}}"}"""));

        Assert.Equal(500, row["Notes"]!.GetValue<string>().Length);
        Assert.False(row.ContainsKey(RecordShaper.TruncatedKey));
    }

    [Fact]
    public void Drops_hidden_and_unknown_fields()
    {
        var row = new RecordShaper(s_schema).Shape(Record("""{"6": "Apollo", "12": 987654, "99": "mystery"}"""));

        Assert.Equal("""{"Name":"Apollo"}""", row.ToJsonString());
    }

    [Fact]
    public void Empty_text_becomes_null()
    {
        var row = new RecordShaper(s_schema).Shape(Record("""{"11": ""}"""));

        Assert.Equal("""{"Notes":null}""", row.ToJsonString());
    }

    private static Record Record(string json) =>
        new(JsonNode.Parse(json)!.AsObject().Select(p => KeyValuePair.Create(int.Parse(p.Key, System.Globalization.CultureInfo.InvariantCulture), JsonElement.Parse(p.Value?.ToJsonString() ?? "null"))));
}
