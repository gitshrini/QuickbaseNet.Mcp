using System.Text.Json.Nodes;

namespace QuickbaseNet.Mcp.Tests.Fakes;

/// <summary>A small realm with a projects app and an app the server is not allowed to see.</summary>
public static class SampleRealm
{
    public const string AppId = "bqprojapp";
    public const string OtherAppId = "bqhrapp01";
    public const string Projects = "bqprojects";
    public const string Tasks = "bqtasks01";
    public const string Payroll = "bqpayroll";
    public const string SecretNote = "classified merger plan";
    public const string SecretSsn = "123-45-6789";
    public const int SecretSalary = 987654;

    public static FakeQuickbase Create()
    {
        var realm = new FakeQuickbase();
        realm.Apps[AppId] = new JsonObject
        {
            ["id"] = AppId,
            ["name"] = "Project Tracker",
            ["description"] = "Sandbox app for tests",
            ["timeZone"] = "(UTC-05:00) Eastern Time (US & Canada)",
            ["dateFormat"] = "YYYY-MM-DD",
        };
        realm.Apps[OtherAppId] = new JsonObject { ["id"] = OtherAppId, ["name"] = "HR" };

        realm.Tables[AppId] =
        [
            Table(Projects, "Projects", "Active and past projects"),
            Table(Tasks, "Tasks", "Work items"),
        ];
        realm.Tables[OtherAppId] = [Table(Payroll, "Payroll", null)];

        realm.Fields[Projects] =
        [
            Field(1, "Date Created", "timestamp", mode: "", readOnly: true),
            Field(2, "Date Modified", "timestamp"),
            Field(3, "Record ID#", "recordid", unique: true, byDefault: true),
            Field(6, "Name", "text", required: true, unique: true, byDefault: true),
            Field(7, "Status", "text-multiple-choice", byDefault: true, choices: ["Open", "Closed", "On Hold"]),
            Field(8, "Budget", "currency", byDefault: true),
            Field(9, "Spent", "currency", byDefault: true),
            Field(10, "Due Date", "date", byDefault: true),
            Field(11, "Notes", "text-multi-line", byDefault: true),
            Field(12, "Salary", "numeric", byDefault: true),
            Field(13, "SSN", "text", byDefault: true),
            Field(14, "Over Budget", "checkbox", mode: "formula"),
            Field(15, "Tags", "multitext"),
            Field(16, "Owner", "user"),
            Field(17, "Attachment", "file"),
        ];

        realm.Fields[Tasks] =
        [
            Field(3, "Record ID#", "recordid", unique: true, byDefault: true),
            Field(6, "Title", "text", required: true, byDefault: true),
            Field(7, "Done", "checkbox", byDefault: true),
        ];

        realm.Fields[Payroll] = [Field(3, "Record ID#", "recordid", byDefault: true), Field(6, "Employee", "text", byDefault: true)];

        realm.Records[Projects] =
        [
            Project(1, "Apollo", "Open", 1000, 1500, "2026-01-15", "Launch site work", "2026-11-30T10:00:00Z"),
            Project(2, "Gemini", "Open", 5000, 1200, "2026-03-01", new string('x', 800), "2026-06-01T08:30:00Z"),
            Project(3, "Mercury", "Closed", 2000, 2500, "2025-12-01", "Wrapped up", "2025-12-05T12:00:00Z"),
            Project(4, "Artemis", "On Hold", 8000, 100, "2026-09-01", "", "2026-02-01T00:00:00Z"),
            Project(5, "Skylab", "Open", 3000, 3200, "2026-05-20", "Over and out", "2026-10-10T16:45:00Z"),
        ];

        realm.Records[Projects][0][17] = realm.AddFile(Projects, 1, 17, "plan.txt", "Phase 1: site survey\nPhase 2: pour"u8.ToArray());

        realm.Records[Tasks] = [Task(1, "Pour concrete", false), Task(2, "Order steel", false), Task(3, "Hire crane", true)];
        realm.Records[Payroll] = [new() { [3] = 1, [6] = "Dana" }];

        realm.Reports["11"] = (Projects, [3, 6, 7, 12, 13], "{7.EX.'Open'}");
        return realm;
    }

    private static JsonObject Table(string id, string name, string? description) => new()
    {
        ["id"] = id,
        ["name"] = name,
        ["description"] = description,
        ["keyFieldId"] = 3,
    };

    private static JsonObject Field(int id, string label, string type, bool required = false, bool unique = false, bool byDefault = false, string? mode = null, bool readOnly = false, string[]? choices = null)
    {
        _ = readOnly;
        var field = new JsonObject
        {
            ["id"] = id,
            ["label"] = label,
            ["fieldType"] = type,
            ["required"] = required,
            ["unique"] = unique,
            ["appearsByDefault"] = byDefault,
        };

        if (!string.IsNullOrEmpty(mode))
        {
            field["mode"] = mode;
        }

        if (choices is not null)
        {
            field["properties"] = new JsonObject { ["choices"] = new JsonArray([.. choices.Select(c => (JsonNode)c)]) };
        }

        return field;
    }

    private static Dictionary<int, JsonNode?> Project(int rid, string name, string status, decimal budget, decimal spent, string due, string notes, string modified) => new()
    {
        [1] = "2025-01-01T00:00:00Z",
        [2] = modified,
        [3] = rid,
        [6] = name,
        [7] = status,
        [8] = budget,
        [9] = spent,
        [10] = due,
        [11] = notes,
        [12] = SecretSalary,
        [13] = SecretSsn,
        [14] = spent > budget,
        [15] = new JsonArray("space", "nasa"),
        [16] = new JsonObject { ["id"] = "5551.abcd", ["email"] = "pat@example.com", ["name"] = "Pat Lee" },
    };

    private static Dictionary<int, JsonNode?> Task(int rid, string title, bool done) => new() { [3] = rid, [6] = title, [7] = done };
}
