using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;

namespace QuickbaseNet.Mcp;

/// <summary>Prompts that walk the model through common questions.</summary>
[McpServerPromptType]
public sealed class QuickbasePrompts(TimeProvider time)
{
    /// <summary>Summarizes a table.</summary>
    [McpServerPrompt(Name = "explore_table", Title = "Explore a table")]
    [Description("Summarize what a Quickbase table holds and which fields matter.")]
    public static string ExploreTable([Description("Table ID.")] string table) =>
        $"""
        Explore the Quickbase table {table}.

        1. Call describe_table for {table}.
        2. Call count_records for {table} with no filter.
        3. Call query_records for {table} with limit 10, sorted by Date Modified descending.

        Then write a short summary: what one record represents, how many records there are,
        the key fields (name or title, status, owner, dates, amounts) and any fields that look
        unused in the sample. Refer to fields by label.
        """;

    /// <summary>Finds records nobody has touched for a while.</summary>
    [McpServerPrompt(Name = "find_stale_records", Title = "Find stale records")]
    [Description("Find records in a table that have not been modified in a given number of days.")]
    public string FindStaleRecords(
        [Description("Table ID.")] string table,
        [Description("Days without changes. Defaults to 30.")] int days = 30)
    {
        var cutoff = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(-Math.Max(days, 1)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"""
            Find records in the Quickbase table {table} that nobody has modified in {days} days.

            1. Call describe_table for {table}. Date Modified is fid 2.
            2. Call count_records for {table} with the filter
               {"{"}"conditions": [{"{"}"field": "2", "operator": "less_than", "value": "{cutoff}"{"}"}]{"}"}.
            3. Call query_records with the same filter, sorted by fid 2 ascending, limit 20.

            Report how many records are stale, list the oldest ones with their main identifying
            field and last modified date, and point out any pattern such as a shared status or owner.
            """;
    }

    /// <summary>Looks for blanks and duplicates.</summary>
    [McpServerPrompt(Name = "data_quality_check", Title = "Data quality check")]
    [Description("Check a table for blanks in required business fields and duplicates on a chosen field.")]
    public static string DataQualityCheck(
        [Description("Table ID.")] string table,
        [Description("Field label or fid to check for duplicate values, such as Email or Project Name.")] string duplicateField) =>
        $"""
        Run a data quality check on the Quickbase table {table}.

        1. Call describe_table for {table}. Pick the fields that matter to the business: required
           fields plus fields such as owner, status, due date or amount. Skip built-in fields 1 to 5.
        2. For each of those fields call count_records with an is_empty condition on it.
        3. Call query_records for {table} with fields [{duplicateField}, Record ID#] sorted by
           {duplicateField}, using next_skip to page if needed, and find values that appear more than once.

        Report a table of fields with their blank counts, then the duplicated {duplicateField} values
        with the Record ID#s that share them. Suggest fixes but do not change any data.
        """;
}
