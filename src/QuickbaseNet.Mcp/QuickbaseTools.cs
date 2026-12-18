using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace QuickbaseNet.Mcp;

/// <summary>Read tools. Registered in every mode.</summary>
[McpServerToolType]
public sealed class QuickbaseTools(QuickbaseClient client, AppCatalog catalog, SchemaCache schemas, ServerSettings settings, ToolCalls calls)
{
    /// <summary>Rows returned when the model does not pass a limit.</summary>
    public const int DefaultLimit = 50;

    /// <summary>Gets an app and its tables.</summary>
    [McpServerTool(Name = "get_app", Title = "Get app", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Gets a Quickbase app's name, description, time zone and tables. Use it first to learn what an app holds and to find table IDs.")]
    public Task<JsonObject> GetApp(
        [Description("App ID, the part after /db/ in the app's URL. Leave out when only one app is allowed.")] string? appId = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("get_app", async call =>
        {
            var id = call.App = AppId(appId);
            var app = await catalog.GetAppAsync(id, cancellationToken).ConfigureAwait(false);
            var tables = await catalog.ListTablesAsync(id, cancellationToken).ConfigureAwait(false);
            return new JsonObject
            {
                ["app_id"] = app.Id,
                ["name"] = app.Name,
                ["description"] = string.IsNullOrWhiteSpace(app.Description) ? null : app.Description,
                ["time_zone"] = app.TimeZone,
                ["date_format"] = app.DateFormat,
                ["tables"] = TablesJson(tables),
            };
        });

    /// <summary>Lists the tables of an app.</summary>
    [McpServerTool(Name = "list_tables", Title = "List tables", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the tables you can use in a Quickbase app, with their IDs and descriptions. Use it to find the table ID other tools need.")]
    public Task<JsonObject> ListTables(
        [Description("App ID. Leave out when only one app is allowed.")] string? appId = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("list_tables", async call =>
        {
            var id = call.App = AppId(appId);
            var tables = await catalog.ListTablesAsync(id, cancellationToken).ConfigureAwait(false);
            call.Rows = tables.Count;
            return new JsonObject
            {
                ["summary"] = $"{Summary.Count(tables.Count, "table")} in app {id}.",
                ["tables"] = TablesJson(tables),
            };
        });

    /// <summary>Describes the fields of a table.</summary>
    [McpServerTool(Name = "describe_table", Title = "Describe table", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists a table's fields with fid, label, type, required, unique and the choices of multiple-choice fields. Call it before filtering, sorting or writing so you use real labels.")]
    public Task<JsonObject> DescribeTable(
        [Description("Table ID from list_tables.")] string table,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("describe_table", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            call.Rows = schema.Visible.Count;
            return schema.ToJson();
        });

    /// <summary>Queries records.</summary>
    [McpServerTool(Name = "query_records", Title = "Query records", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Reads records from a table with an optional filter, sort and paging. Use it to look up or list records. When the result has next_skip, call again with skip set to it for the next page.")]
    public Task<JsonObject> QueryRecords(
        [Description("Table ID from list_tables.")] string table,
        [Description("Field labels or fids to return. Leave out for the table's default columns.")] string[]? fields = null,
        [Description("Structured filter. Leave out to match every record.")] FilterInput? filter = null,
        [Description("Advanced: raw Quickbase query such as {7.EX.'Open'}AND{9.GT.'100'}. Prefer filter. Combined with filter using AND.")] string? where = null,
        [Description("Sort keys, applied in order.")] SortInput[]? sort = null,
        [Description("Most records to return. Defaults to 50 and is capped by the server's row limit.")] int? limit = null,
        [Description("Records to skip, for paging. Use next_skip from the previous result.")] int? skip = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("query_records", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            var whereClause = call.Filter = FilterParser.Build(filter, where, schema);
            var top = Limit(limit);
            var offset = Math.Max(skip ?? 0, 0);

            var page = await client.Records.QueryAsync(new RecordQuery
            {
                From = schema.TableId,
                Select = Select(fields, schema),
                Where = whereClause,
                SortBy = FilterParser.Sorts(sort, schema),
                Options = new QueryOptions { Skip = offset, Top = top },
            }, cancellationToken).ConfigureAwait(false);

            call.Rows = page.Records.Count;
            return Page(page, schema, offset, limit > top ? top : null);
        });

    /// <summary>Reads a file attachment.</summary>
    [McpServerTool(Name = "get_file", Title = "Get file", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Reads a file attached to a record. Text files come back as text and other files as base64. Files over 1 MB are refused.")]
    public Task<JsonObject> GetFile(
        [Description("Table ID from list_tables.")] string table,
        [Description("Record ID# of the record.")] long recordId,
        [Description("Label or fid of the file field.")] string field,
        [Description("Version to read. Leave out for the latest.")] int? version = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("get_file", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            var fileField = FileContent.FileField(schema, field);

            var attachment = await FileContent.AttachmentAsync(client, schema, recordId, fileField, cancellationToken).ConfigureAwait(false);
            var target = version is { } number
                ? attachment?.Versions.FirstOrDefault(v => v.VersionNumber == number)
                    ?? throw new McpException($"{fileField.Label} on record {recordId} has no version {number}.")
                : attachment?.Latest ?? throw new McpException($"{fileField.Label} on record {recordId} is empty.");

            using var buffer = new MemoryStream();
            await client.Files.DownloadToAsync(schema.TableId, recordId, fileField.Fid, target.VersionNumber, new LimitedStream(buffer, FileContent.MaxBytes), cancellationToken).ConfigureAwait(false);

            var content = buffer.ToArray();
            call.Rows = 1;
            var result = new JsonObject
            {
                ["file_name"] = target.FileName,
                ["version"] = target.VersionNumber,
                ["versions"] = attachment!.Versions.Count,
                ["size"] = FileContent.Size(content.Length),
            };

            FileContent.Write(result, content);
            return result;
        });

    /// <summary>Counts records.</summary>
    [McpServerTool(Name = "count_records", Title = "Count records", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Counts the records in a table that match a filter without returning them. Use it for how-many questions.")]
    public Task<JsonObject> CountRecords(
        [Description("Table ID from list_tables.")] string table,
        [Description("Structured filter. Leave out to count every record.")] FilterInput? filter = null,
        [Description("Advanced: raw Quickbase query. Prefer filter. Combined with filter using AND.")] string? where = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("count_records", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            var whereClause = call.Filter = FilterParser.Build(filter, where, schema);
            var total = await Count(client, schema.TableId, whereClause, cancellationToken).ConfigureAwait(false);
            call.Rows = total;
            return new JsonObject { ["totalRecords"] = total };
        });

    /// <summary>Runs a saved report.</summary>
    [McpServerTool(Name = "run_report", Title = "Run report", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Runs a saved Quickbase report and returns one page of its rows. Use it when the user names a report or its ID. When the result has next_skip, call again with skip set to it.")]
    public Task<JsonObject> RunReport(
        [Description("Table ID the report belongs to.")] string table,
        [Description("Report ID, the number after qid= or /report/ in the report's URL.")] string reportId,
        [Description("Most records to return. Defaults to 50 and is capped by the server's row limit.")] int? limit = null,
        [Description("Records to skip, for paging.")] int? skip = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("run_report", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            call.Filter = "report " + reportId;
            var top = Limit(limit);
            var offset = Math.Max(skip ?? 0, 0);
            var page = await client.Reports.RunAsync(schema.TableId, reportId, offset, top, cancellationToken).ConfigureAwait(false);
            call.Rows = page.Records.Count;
            return Page(page, schema, offset, limit > top ? top : null);
        });

    internal static async Task<int> Count(QuickbaseClient client, string tableId, string? where, CancellationToken cancellationToken)
    {
        var page = await client.Records.QueryAsync(new RecordQuery
        {
            From = tableId,
            Select = [3],
            Where = where,
            Options = new QueryOptions { Top = 1 },
        }, cancellationToken).ConfigureAwait(false);

        return page.TotalRecords;
    }

    internal static IReadOnlyList<int> DefaultColumns(TableSchema schema)
    {
        var columns = schema.Visible.Where(f => f.AppearsByDefault).Select(f => f.Fid).ToList();
        if (schema.Find(3) is not null && !columns.Contains(3))
        {
            columns.Insert(0, 3);
        }

        return columns.Count > 0 ? columns : [.. schema.Visible.Take(20).Select(f => f.Fid)];
    }

    private string AppId(string? appId)
    {
        if (!string.IsNullOrWhiteSpace(appId))
        {
            return appId.Trim();
        }

        return settings.AllowedApps.Count == 1
            ? settings.AllowedApps.First()
            : throw new McpException($"appId is required. Allowed apps: {string.Join(", ", settings.AllowedApps)}.");
    }

    private int Limit(int? limit) => Math.Clamp(limit ?? Math.Min(DefaultLimit, settings.MaxRows), 1, settings.MaxRows);

    // Without an explicit list Quickbase returns its default columns, which can include hidden fields.
    // Asking for visible fields only keeps hidden values off the wire as well as out of the response.
    private static IReadOnlyList<int> Select(string[]? fields, TableSchema schema) =>
        fields is { Length: > 0 } ? [.. fields.Select(f => schema.Resolve(f).Fid).Distinct()] : DefaultColumns(schema);

    private static JsonObject Page(RecordPage<Record> page, TableSchema schema, int skip, int? cappedAt)
    {
        var result = new JsonObject
        {
            ["summary"] = Summary.Returned(page.Records.Count, page.TotalRecords)
                + (cappedAt is { } cap ? $" Limit capped at {cap} by the server." : ""),
            ["records"] = new RecordShaper(schema).ShapeAll(page.Records),
        };

        if (page.Records.Count > 0 && skip + page.Records.Count < page.TotalRecords)
        {
            result["next_skip"] = skip + page.Records.Count;
        }

        return result;
    }

    private static JsonArray TablesJson(IEnumerable<Table> tables) =>
    [
        .. tables.Select(t => (JsonNode)new JsonObject
        {
            ["table_id"] = t.Id,
            ["name"] = t.Name,
            ["description"] = string.IsNullOrWhiteSpace(t.Description) ? null : t.Description,
        }),
    ];
}
