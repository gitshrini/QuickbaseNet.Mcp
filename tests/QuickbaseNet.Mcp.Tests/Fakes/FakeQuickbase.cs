using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace QuickbaseNet.Mcp.Tests.Fakes;

/// <summary>In-memory Quickbase realm that answers the REST calls QuickbaseClient makes.</summary>
public sealed class FakeQuickbase : HttpMessageHandler
{
    public Dictionary<string, JsonObject> Apps { get; } = [];

    public Dictionary<string, List<JsonObject>> Tables { get; } = [];

    public Dictionary<string, List<JsonObject>> Fields { get; } = [];

    public Dictionary<string, List<Dictionary<int, JsonNode?>>> Records { get; } = [];

    public Dictionary<string, (string Table, int[] Columns, string? Where)> Reports { get; } = [];

    public List<(HttpMethod Method, string Path, string? Body)> Requests { get; } = [];

    /// <summary>Upsert requests that succeed before every later one is rejected with 400. Null never fails.</summary>
    public int? FailUpsertsAfter { get; set; }

    private int _upserts;

    public QuickbaseClient CreateClient() =>
        new(new HttpClient(this, disposeHandler: false), new QuickbaseOptions { Realm = "fake.quickbase.com", UserToken = "test-token" });

    public IEnumerable<string> RequestsTo(string pathStart) =>
        Requests.Where(r => r.Path.StartsWith(pathStart, StringComparison.Ordinal)).Select(r => r.Body ?? "");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery.Replace("/v1/", "", StringComparison.Ordinal);
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add((request.Method, path, body));
        }

        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var route = request.RequestUri.AbsolutePath.Replace("/v1/", "", StringComparison.Ordinal);

        return (request.Method.Method, route) switch
        {
            ("GET", var r) when r.StartsWith("apps/", StringComparison.Ordinal) =>
                Apps.TryGetValue(r["apps/".Length..], out var app) ? Json(app) : NotFound(),
            ("GET", "tables") =>
                Tables.TryGetValue(query["appId"]!, out var tables) ? Json(new JsonArray([.. tables.Select(t => t.DeepClone())])) : NotFound(),
            ("GET", "fields") =>
                Fields.TryGetValue(query["tableId"]!, out var fields) ? Json(new JsonArray([.. fields.Select(f => f.DeepClone())])) : NotFound(),
            ("POST", "records/query") => Query(JsonNode.Parse(body!)!.AsObject()),
            ("POST", var r) when r.StartsWith("reports/", StringComparison.Ordinal) => Report(r.Split('/')[1], query),
            ("POST", "records") when FailUpsertsAfter is { } limit && Interlocked.Increment(ref _upserts) > limit => BadRequest(),
            ("POST", "records") => Upsert(JsonNode.Parse(body!)!.AsObject()),
            ("DELETE", "records") => Delete(JsonNode.Parse(body!)!.AsObject()),
            _ => NotFound(),
        };
    }

    private HttpResponseMessage Query(JsonObject request)
    {
        var table = request["from"]!.GetValue<string>();
        var select = request["select"]?.AsArray().Select(n => n!.GetValue<int>()).ToArray();
        var where = request["where"]?.GetValue<string>();
        var options = request["options"]?.AsObject();
        var skip = options?["skip"]?.GetValue<int>() ?? 0;
        var top = options?["top"]?.GetValue<int>() ?? 100;

        var matching = Rows(table).Where(r => Where.Matches(where, r)).ToList();
        if (request["sortBy"] is JsonArray sorts && sorts.Count > 0)
        {
            var fid = sorts[0]!["fieldId"]!.GetValue<int>();
            var descending = sorts[0]!["order"]!.GetValue<string>() == "DESC";
            matching = descending
                ? [.. matching.OrderByDescending(r => Where.Text(r.GetValueOrDefault(fid)), StringComparer.Ordinal)]
                : [.. matching.OrderBy(r => Where.Text(r.GetValueOrDefault(fid)), StringComparer.Ordinal)];
        }

        return Page(table, matching, select, skip, top);
    }

    private HttpResponseMessage Report(string reportId, System.Collections.Specialized.NameValueCollection query)
    {
        if (!Reports.TryGetValue(reportId, out var report) || report.Table != query["tableId"])
        {
            return NotFound();
        }

        var skip = int.Parse(query["skip"] ?? "0", CultureInfo.InvariantCulture);
        var top = int.Parse(query["top"] ?? "100", CultureInfo.InvariantCulture);
        var matching = Rows(report.Table).Where(r => Where.Matches(report.Where, r)).ToList();
        return Page(report.Table, matching, report.Columns, skip, top);
    }

    private HttpResponseMessage Page(string table, List<Dictionary<int, JsonNode?>> matching, int[]? select, int skip, int top)
    {
        var columns = select ?? [.. Fields[table].Where(f => f["appearsByDefault"]?.GetValue<bool>() == true).Select(f => f["id"]!.GetValue<int>())];
        var data = new JsonArray();
        foreach (var row in matching.Skip(skip).Take(top))
        {
            var record = new JsonObject();
            foreach (var fid in columns)
            {
                record[fid.ToString(CultureInfo.InvariantCulture)] = new JsonObject { ["value"] = row.GetValueOrDefault(fid)?.DeepClone() };
            }

            data.Add(record);
        }

        var fields = new JsonArray([.. columns.Select(fid => Fields[table].First(f => f["id"]!.GetValue<int>() == fid))
            .Select(f => (JsonNode)new JsonObject { ["id"] = f["id"]!.GetValue<int>(), ["label"] = f["label"]!.GetValue<string>(), ["type"] = f["fieldType"]!.GetValue<string>() })]);

        return Json(new JsonObject
        {
            ["data"] = data,
            ["fields"] = fields,
            ["metadata"] = new JsonObject { ["totalRecords"] = matching.Count, ["numRecords"] = data.Count, ["numFields"] = columns.Length, ["skip"] = skip },
        });
    }

    private HttpResponseMessage Upsert(JsonObject request)
    {
        var table = request["to"]!.GetValue<string>();
        var merge = request["mergeFieldId"]?.GetValue<int>() ?? 3;
        var rows = Rows(table);
        List<long> created = [], updated = [], unchanged = [];

        foreach (var item in request["data"]!.AsArray())
        {
            var values = item!.AsObject().ToDictionary(p => int.Parse(p.Key, CultureInfo.InvariantCulture), p => p.Value!["value"]?.DeepClone());
            var existing = values.TryGetValue(merge, out var key) && key is not null
                ? rows.FirstOrDefault(r => Where.Text(r.GetValueOrDefault(merge)) == Where.Text(key))
                : null;

            if (existing is null)
            {
                var rid = rows.Count == 0 ? 1 : rows.Max(r => long.Parse(r[3]!.ToJsonString(), CultureInfo.InvariantCulture)) + 1;
                values[3] = rid;
                rows.Add(values);
                created.Add(rid);
                continue;
            }

            var changed = values.Any(v => Where.Text(existing.GetValueOrDefault(v.Key)) != Where.Text(v.Value));
            foreach (var (fid, value) in values)
            {
                existing[fid] = value;
            }

            (changed ? updated : unchanged).Add(long.Parse(existing[3]!.ToJsonString(), CultureInfo.InvariantCulture));
        }

        return Json(new JsonObject
        {
            ["data"] = new JsonArray(),
            ["metadata"] = new JsonObject
            {
                ["createdRecordIds"] = new JsonArray([.. created.Select(id => (JsonNode)id)]),
                ["updatedRecordIds"] = new JsonArray([.. updated.Select(id => (JsonNode)id)]),
                ["unchangedRecordIds"] = new JsonArray([.. unchanged.Select(id => (JsonNode)id)]),
                ["totalNumberOfRecordsProcessed"] = created.Count + updated.Count + unchanged.Count,
            },
        });
    }

    private HttpResponseMessage Delete(JsonObject request)
    {
        var rows = Rows(request["from"]!.GetValue<string>());
        var deleted = rows.RemoveAll(r => Where.Matches(request["where"]!.GetValue<string>(), r));
        return Json(new JsonObject { ["numberDeleted"] = deleted });
    }

    private List<Dictionary<int, JsonNode?>> Rows(string table) =>
        Records.TryGetValue(table, out var rows) ? rows : Records[table] = [];

    private static HttpResponseMessage Json(JsonNode node) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage BadRequest() => new(HttpStatusCode.BadRequest)
    {
        Content = new StringContent("""{"message":"Bad Request","description":"Rejected by the test."}""", Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage NotFound() => new(HttpStatusCode.NotFound)
    {
        Content = new StringContent("""{"message":"Not found","description":"No such resource."}""", Encoding.UTF8, "application/json"),
    };
}
