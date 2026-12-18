using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace QuickbaseNet.Mcp;

/// <summary>Preview and apply tools. Registered only in write mode.</summary>
[McpServerToolType]
public sealed class ChangeTools(QuickbaseClient client, SchemaCache schemas, ChangeStore changes, ServerSettings settings, ToolCalls calls)
{
    private const int LookupBatch = 100;
    private const int SampleSize = 5;

    /// <summary>Tool names this type registers.</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "preview_upsert", "apply_upsert", "preview_delete", "apply_delete", "preview_attach_file", "apply_attach_file",
    };

    /// <summary>Previews an upsert.</summary>
    [McpServerTool(Name = "preview_upsert", Title = "Preview create or update", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Checks records you want to create or update and shows what would change, without writing anything. Returns a change_id, valid for 5 minutes, to pass to apply_upsert once the user agrees. Rows whose merge field matches an existing record update it. Other rows create new records.")]
    public Task<JsonObject> PreviewUpsert(
        [Description("Table ID from list_tables.")] string table,
        [Description("Records to write. Each is an object keyed by field label or fid, such as {\"Status\": \"Done\", \"Record ID#\": 12}. A null value clears the field.")] JsonObject[] records,
        [Description("Unique field label or fid used to match existing records. Defaults to the table's key field, usually Record ID#.")] string? mergeField = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("preview_upsert", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;

            if (records is not { Length: > 0 })
            {
                throw new McpException("records is empty. Pass at least one record.");
            }

            if (records.Length > settings.MaxRows)
            {
                throw new McpException($"{records.Length} records is more than the limit of {settings.MaxRows} per change. Split them into smaller batches.");
            }

            var merge = mergeField is null
                ? schema.Find(schema.KeyFieldId) ?? throw new McpException("The table's key field is hidden. Pass mergeField.")
                : schema.Resolve(mergeField);
            if (merge.Fid != schema.KeyFieldId && merge.Fid != 3 && !merge.Unique)
            {
                throw new McpException($"{merge.Label} is not unique, so it cannot match existing records. Use the key field or a unique field.");
            }

            var plan = BuildPlan(records, schema, merge);
            var existing = await FindExistingAsync(schema, merge, plan, cancellationToken).ConfigureAwait(false);

            var items = new JsonArray();
            int creates = 0, updates = 0, unchanged = 0;
            foreach (var row in plan.Rows)
            {
                var key = row.Values.TryGetValue(merge.Fid, out var mergeValue) ? RowValues.Key(mergeValue) : null;
                if (key is not null && existing.TryGetValue(key, out var current))
                {
                    var diff = Diff(row.Values, current, schema, merge.Fid);
                    var action = diff.Count == 0 ? "unchanged" : "update";
                    if (diff.Count == 0)
                    {
                        unchanged++;
                    }
                    else
                    {
                        updates++;
                    }

                    items.Add((JsonNode)new JsonObject { ["row"] = row.Number, ["action"] = action, ["record_id"] = current.Rid, ["fields"] = diff });
                    continue;
                }

                if (merge.Fid == 3 && key is not null)
                {
                    plan.Problems.Add($"Row {row.Number}: no record has Record ID# {key}. Leave Record ID# out to create a new record.");
                    continue;
                }

                foreach (var missing in schema.Visible.Where(f => f.Required && !f.ReadOnly && f.Fid != 3 && !row.Values.ContainsKey(f.Fid)))
                {
                    plan.Problems.Add($"Row {row.Number}: creates a record but leaves required field {missing.Label} empty.");
                }

                creates++;
                items.Add((JsonNode)new JsonObject { ["row"] = row.Number, ["action"] = "create", ["fields"] = Shape(row.Values, schema) });
            }

            call.Rows = records.Length;
            var result = new JsonObject
            {
                ["summary"] = $"{Summary.Count(creates, "create")}, {Summary.Count(updates, "update")}, {unchanged} unchanged. "
                    + (plan.Problems.Count == 0 ? "No problems." : $"{Summary.Count(plan.Problems.Count, "problem")}, so nothing can be applied until they are fixed."),
                ["changes"] = items,
            };

            if (plan.Problems.Count > 0)
            {
                result["problems"] = new JsonArray([.. plan.Problems.Select(p => (JsonNode)p)]);
                call.Outcome = "rejected";
            }

            if (plan.Warnings.Count > 0)
            {
                result["warnings"] = new JsonArray([.. plan.Warnings.Select(w => (JsonNode)w)]);
            }

            if (plan.Problems.Count == 0 && creates + updates > 0)
            {
                var change = await changes.AddAsync(new PendingChange
                {
                    Kind = ChangeKind.Upsert,
                    Caller = calls.CallerId,
                    AppId = schema.AppId,
                    TableId = schema.TableId,
                    MergeFieldId = merge.Fid,
                    Rows = [.. plan.Rows.Select(r => r.Values)],
                }, cancellationToken).ConfigureAwait(false);

                call.ChangeId = change.Id;
                result["change_id"] = change.Id;
                result["expires_at"] = change.ExpiresAt.ToString("u", System.Globalization.CultureInfo.InvariantCulture);
            }

            return result;
        });

    /// <summary>Applies a previewed upsert.</summary>
    [McpServerTool(Name = "apply_upsert", Title = "Apply create or update", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Writes the records shown by preview_upsert. Only call it after the user has seen the preview and agreed. A change_id works once and expires after 5 minutes.")]
    public Task<JsonObject> ApplyUpsert(
        [Description("change_id returned by preview_upsert.")] string changeId,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("apply_upsert", async call =>
        {
            call.ChangeId = changeId;
            var change = await changes.TakeAsync(changeId, ChangeKind.Upsert, calls.CallerId, cancellationToken).ConfigureAwait(false);
            call.Table = change.TableId;
            call.App = change.AppId;
            await schemas.GetAsync(change.TableId, cancellationToken).ConfigureAwait(false);

            var rows = change.Rows.Select(row =>
            {
                var data = new RecordData();
                foreach (var (fid, value) in row)
                {
                    data[fid] = value;
                }

                return data;
            });

            UpsertResult result;
            try
            {
                result = await client.Records.UpsertAsync(
                    change.TableId,
                    rows,
                    new UpsertOptions { MergeFieldId = change.MergeFieldId, WriteNulls = true },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (UpsertException ex) when (ex.FailedRowIndex > 0)
            {
                // Earlier batches are saved and the change_id is spent, so say exactly what landed.
                call.Outcome = "partial";
                call.Rows = ex.Completed.CreatedRecordIds.Count + ex.Completed.UpdatedRecordIds.Count;
                return PartialUpsert(ex, change.Rows.Count);
            }

            call.Rows = result.CreatedRecordIds.Count + result.UpdatedRecordIds.Count;
            var output = new JsonObject
            {
                ["summary"] = $"Created {result.CreatedRecordIds.Count}, updated {result.UpdatedRecordIds.Count}, unchanged {result.UnchangedRecordIds.Count}."
                    + (result.HasErrors ? $" {Summary.Count(result.LineErrors.Count, "row")} failed." : ""),
                ["created_record_ids"] = Ids(result.CreatedRecordIds),
                ["updated_record_ids"] = Ids(result.UpdatedRecordIds),
            };

            if (result.HasErrors)
            {
                call.Outcome = "partial";
                var errors = new JsonObject();
                foreach (var (line, messages) in result.LineErrors.OrderBy(e => e.Key))
                {
                    errors["row " + line] = new JsonArray([.. messages.Select(m => (JsonNode)m)]);
                }

                output["errors"] = errors;
            }

            return output;
        });

    // The inner message already carries Quickbase's description; never the raw body.
    private static string Reason(UpsertException ex) => (ex.InnerException?.Message ?? ex.Message).TrimEnd('.') + ".";

    private static JsonObject PartialUpsert(UpsertException ex, int total)
    {
        var first = ex.FailedRowIndex + 1;
        var last = ex.FailedRowIndex + ex.FailedRowCount;
        var saved = ex.Completed;
        var summary = $"Saved rows 1-{ex.FailedRowIndex} of {total} (created {saved.CreatedRecordIds.Count}, updated {saved.UpdatedRecordIds.Count}, unchanged {saved.UnchangedRecordIds.Count}). "
            + $"Rows {first}-{last} failed: {Reason(ex)} "
            + (ex.OutcomeUnknown
                ? $"Quickbase may have saved rows {first}-{last}; check them before retrying. "
                : $"Rows {first}-{last} were not saved. ")
            + (last < total ? $"Rows after {last} were not sent. " : "")
            + $"Run preview_upsert again with rows {first}-{total} to finish.";

        return new JsonObject
        {
            ["summary"] = summary,
            ["created_record_ids"] = Ids(saved.CreatedRecordIds),
            ["updated_record_ids"] = Ids(saved.UpdatedRecordIds),
            ["failed_rows"] = new JsonObject { ["from"] = first, ["to"] = last, ["outcome_unknown"] = ex.OutcomeUnknown },
        };
    }

    /// <summary>Previews attaching a file.</summary>
    [McpServerTool(Name = "preview_attach_file", Title = "Preview file attachment", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Checks a file you want to attach to a record and shows what would change, without writing anything. Pass the contents as text or base64, up to 1 MB. Returns a change_id, valid for 5 minutes, to pass to apply_attach_file once the user agrees. Attaching adds a new version; earlier versions stay.")]
    public Task<JsonObject> PreviewAttachFile(
        [Description("Table ID from list_tables.")] string table,
        [Description("Record ID# of the record.")] long recordId,
        [Description("Label or fid of the file field.")] string field,
        [Description("File name, such as report.csv.")] string fileName,
        [Description("File contents as text. Use for text files.")] string? text = null,
        [Description("File contents as base64. Use for binary files.")] string? contentBase64 = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("preview_attach_file", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            var fileField = FileContent.FileField(schema, field);
            var name = fileName?.Trim() is { Length: > 0 } trimmed && trimmed.IndexOfAny(['/', '\\']) < 0
                ? trimmed
                : throw new McpException("fileName must be a plain file name such as report.csv.");
            var content = FileContent.Read(text, contentBase64);

            var current = await FileContent.AttachmentAsync(client, schema, recordId, fileField, cancellationToken).ConfigureAwait(false);
            var change = await changes.AddAsync(new PendingChange
            {
                Kind = ChangeKind.AttachFile,
                Caller = calls.CallerId,
                AppId = schema.AppId,
                TableId = schema.TableId,
                RecordId = recordId,
                FileFieldId = fileField.Fid,
                FileName = name,
                FileContent = Convert.ToBase64String(content),
            }, cancellationToken).ConfigureAwait(false);

            call.ChangeId = change.Id;
            call.Rows = 1;
            var summary = $"Would attach {name} ({FileContent.Size(content.Length)}) to {fileField.Label} on record {recordId}";
            summary += current?.Latest is { } latest
                ? $" as version {(current.Versions.Max(v => v.VersionNumber) + 1).ToString(CultureInfo.InvariantCulture)}. The current file, {latest.FileName}, stays as version {latest.VersionNumber.ToString(CultureInfo.InvariantCulture)}."
                : ". The field is empty now.";

            return new JsonObject
            {
                ["summary"] = summary,
                ["change_id"] = change.Id,
                ["expires_at"] = change.ExpiresAt.ToString("u", CultureInfo.InvariantCulture),
            };
        });

    /// <summary>Applies a previewed file attachment.</summary>
    [McpServerTool(Name = "apply_attach_file", Title = "Apply file attachment", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Attaches the file shown by preview_attach_file. Only call it after the user has seen the preview and agreed. A change_id works once and expires after 5 minutes.")]
    public Task<JsonObject> ApplyAttachFile(
        [Description("change_id returned by preview_attach_file.")] string changeId,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("apply_attach_file", async call =>
        {
            call.ChangeId = changeId;
            var change = await changes.TakeAsync(changeId, ChangeKind.AttachFile, calls.CallerId, cancellationToken).ConfigureAwait(false);
            call.Table = change.TableId;
            call.App = change.AppId;
            await schemas.GetAsync(change.TableId, cancellationToken).ConfigureAwait(false);

            var recordId = change.RecordId!.Value;
            var attachment = await client.Files.UploadAsync(
                change.TableId,
                recordId,
                change.FileFieldId!.Value,
                change.FileName!,
                Convert.FromBase64String(change.FileContent!),
                cancellationToken).ConfigureAwait(false);

            call.Rows = 1;
            var version = attachment?.Latest?.VersionNumber;
            return new JsonObject
            {
                ["summary"] = version is null
                    ? $"Attached {change.FileName} to record {recordId}."
                    : $"Attached {change.FileName} to record {recordId} as version {version.Value.ToString(CultureInfo.InvariantCulture)}.",
                ["record_id"] = recordId,
                ["version"] = version,
            };
        });

    /// <summary>Previews a delete.</summary>
    [McpServerTool(Name = "preview_delete", Title = "Preview delete", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows how many records a delete would remove and a sample of 5, without deleting anything. Returns a change_id, valid for 5 minutes, to pass to apply_delete once the user agrees. A filter is required.")]
    public Task<JsonObject> PreviewDelete(
        [Description("Table ID from list_tables.")] string table,
        [Description("Structured filter that picks the records to delete.")] FilterInput? filter = null,
        [Description("Advanced: raw Quickbase query. Prefer filter. Combined with filter using AND.")] string? where = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("preview_delete", async call =>
        {
            call.Table = table;
            var schema = await schemas.GetAsync(table, cancellationToken).ConfigureAwait(false);
            call.App = schema.AppId;
            var whereClause = call.Filter = FilterParser.Build(filter, where, schema)
                ?? throw new McpException("A filter is required. This server never deletes every record in a table.");

            var page = await client.Records.QueryAsync(new RecordQuery
            {
                From = schema.TableId,
                Select = QuickbaseTools.DefaultColumns(schema),
                Where = whereClause,
                Options = new QueryOptions { Top = SampleSize },
            }, cancellationToken).ConfigureAwait(false);

            var total = page.TotalRecords;
            call.Rows = total;
            var result = new JsonObject
            {
                ["total_matching"] = total,
                ["sample"] = new RecordShaper(schema).ShapeAll(page.Records),
            };

            if (total == 0)
            {
                result["summary"] = "No records match. Nothing would be deleted.";
                return result;
            }

            if (total > settings.MaxRows)
            {
                call.Outcome = "rejected";
                result["summary"] = $"{Summary.Count(total)} match, more than the limit of {settings.MaxRows} per delete. Narrow the filter.";
                return result;
            }

            var change = await changes.AddAsync(new PendingChange
            {
                Kind = ChangeKind.Delete,
                Caller = calls.CallerId,
                AppId = schema.AppId,
                TableId = schema.TableId,
                Where = whereClause,
                MatchCount = total,
            }, cancellationToken).ConfigureAwait(false);

            call.ChangeId = change.Id;
            result["summary"] = $"{Summary.Count(total)} would be deleted from {schema.Name}. Showing {page.Records.Count}.";
            result["change_id"] = change.Id;
            result["expires_at"] = change.ExpiresAt.ToString("u", System.Globalization.CultureInfo.InvariantCulture);
            return result;
        });

    /// <summary>Applies a previewed delete.</summary>
    [McpServerTool(Name = "apply_delete", Title = "Apply delete", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Deletes the records shown by preview_delete. Only call it after the user has seen the preview and agreed. Deleted records cannot be restored. A change_id works once and expires after 5 minutes.")]
    public Task<JsonObject> ApplyDelete(
        [Description("change_id returned by preview_delete.")] string changeId,
        McpServer? server = null,
        CancellationToken cancellationToken = default) =>
        calls.RunAsync("apply_delete", async call =>
        {
            call.ChangeId = changeId;
            var change = await changes.TakeAsync(changeId, ChangeKind.Delete, calls.CallerId, cancellationToken).ConfigureAwait(false);
            call.Table = change.TableId;
            call.App = change.AppId;
            call.Filter = change.Where;
            var schema = await schemas.GetAsync(change.TableId, cancellationToken).ConfigureAwait(false);

            // Count again: the filter is re-run at delete time, so rows added since the preview would go too.
            var total = await QuickbaseTools.Count(client, schema.TableId, change.Where, cancellationToken).ConfigureAwait(false);
            if (total > settings.MaxRows)
            {
                throw new McpException($"Refusing to delete {Summary.Count(total)}. The limit is {settings.MaxRows} per call.");
            }

            if (total != change.MatchCount)
            {
                throw new McpException($"{Summary.Count(total)} match now but {change.MatchCount} matched at preview. Nothing was deleted. Run preview_delete again.");
            }

            if (!await ConfirmAsync(server, $"Delete {Summary.Count(total)} from {schema.Name}? This cannot be undone.", cancellationToken).ConfigureAwait(false))
            {
                call.Outcome = "declined";
                return new JsonObject { ["summary"] = "The user declined. Nothing was deleted.", ["deleted"] = 0 };
            }

            var deleted = await client.Records.DeleteAsync(schema.TableId, change.Where!, cancellationToken).ConfigureAwait(false);
            call.Rows = deleted;
            return new JsonObject { ["summary"] = $"Deleted {Summary.Count(deleted)} from {schema.Name}.", ["deleted"] = deleted };
        });

    private static async Task<bool> ConfirmAsync(McpServer? server, string message, CancellationToken cancellationToken)
    {
        if (server?.ClientCapabilities?.Elicitation is null)
        {
            return true;
        }

        try
        {
            var answer = await server.ElicitAsync(new ElicitRequestParams
            {
                Message = message,
                RequestedSchema = new ElicitRequestParams.RequestSchema
                {
                    Properties = { ["confirm"] = new ElicitRequestParams.BooleanSchema { Title = "Delete these records", Default = false } },
                    Required = ["confirm"],
                },
            }, cancellationToken).ConfigureAwait(false);

            return answer.Action == "accept"
                && answer.Content?.TryGetValue("confirm", out var confirm) == true
                && confirm.ValueKind == JsonValueKind.True;
        }
        catch (InvalidOperationException)
        {
            // Stateless HTTP cannot send requests back to the client. The change_id step is the check there.
            return true;
        }
    }

    private static UpsertPlan BuildPlan(JsonObject[] records, TableSchema schema, SchemaField merge)
    {
        var plan = new UpsertPlan();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < records.Length; i++)
        {
            var number = i + 1;
            var values = new Dictionary<int, JsonElement>();
            foreach (var (name, node) in records[i] ?? [])
            {
                SchemaField field;
                try
                {
                    field = schema.Resolve(name);
                }
                catch (McpException ex)
                {
                    plan.Problems.Add($"Row {number}: {ex.Message}");
                    continue;
                }

                if (field.ReadOnly)
                {
                    plan.Problems.Add($"Row {number}: {field.Label} is calculated by Quickbase and cannot be written.");
                    continue;
                }

                if (RowValues.Normalize(node, field, out var problem, out var warning) is { } value)
                {
                    values[field.Fid] = value;
                }
                else
                {
                    plan.Problems.Add($"Row {number}: {problem}");
                }

                if (warning is not null)
                {
                    plan.Warnings.Add($"Row {number}: {warning}");
                }
            }

            if (values.TryGetValue(merge.Fid, out var key) && RowValues.Key(key) is { } text)
            {
                if (seen.TryGetValue(text, out var first))
                {
                    plan.Problems.Add($"Rows {first} and {number} both have {merge.Label} {text}.");
                }
                else
                {
                    seen[text] = number;
                }
            }

            plan.Rows.Add(new PlannedRow(number, values));
        }

        return plan;
    }

    private async Task<Dictionary<string, Record>> FindExistingAsync(TableSchema schema, SchemaField merge, UpsertPlan plan, CancellationToken cancellationToken)
    {
        var keys = plan.Rows
            .Where(r => r.Values.TryGetValue(merge.Fid, out var v) && RowValues.Key(v) is not null)
            .Select(r => r.Values[merge.Fid])
            .DistinctBy(RowValues.Key)
            .ToList();

        var found = new Dictionary<string, Record>(StringComparer.Ordinal);
        if (keys.Count == 0)
        {
            return found;
        }

        int[] select = [.. new[] { 3, merge.Fid }.Concat(plan.Rows.SelectMany(r => r.Values.Keys)).Distinct()];
        foreach (var chunk in keys.Chunk(LookupBatch))
        {
            var page = await client.Records.QueryAsync(new RecordQuery
            {
                From = schema.TableId,
                Select = select,
                Where = Filter.Any([.. chunk.Select(v => Filter.Fid(merge.Fid).Is(v))]),
                Options = new QueryOptions { Top = chunk.Length },
            }, cancellationToken).ConfigureAwait(false);

            foreach (var record in page.Records)
            {
                if (record.TryGetValue(merge.Fid, out var value) && RowValues.Key(value) is { } key)
                {
                    found[key] = record;
                }
            }
        }

        return found;
    }

    private static JsonObject Diff(Dictionary<int, JsonElement> values, Record current, TableSchema schema, int mergeFid)
    {
        var diff = new JsonObject();
        foreach (var (fid, value) in values)
        {
            if (fid == mergeFid || schema.Find(fid) is not { } field)
            {
                continue;
            }

            var before = current.TryGetValue(fid, out var old) ? RecordShaper.Value(old, field, out _) : null;
            var after = RecordShaper.Value(value, field, out _);
            if (!JsonNode.DeepEquals(Normalize(before), Normalize(after)))
            {
                diff[field.Label] = new JsonObject { ["from"] = before, ["to"] = after };
            }
        }

        return diff;
    }

    private static JsonNode? Normalize(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<decimal>(out var number) ? JsonValue.Create(number) : node;

    private static JsonObject Shape(Dictionary<int, JsonElement> values, TableSchema schema)
    {
        var shaped = new JsonObject();
        foreach (var (fid, value) in values)
        {
            if (schema.Find(fid) is { } field)
            {
                shaped[field.Label] = RecordShaper.Value(value, field, out _);
            }
        }

        return shaped;
    }

    private static JsonArray Ids(IEnumerable<long> ids) => [.. ids.Select(id => (JsonNode)id)];

    private sealed record PlannedRow(int Number, Dictionary<int, JsonElement> Values);

    private sealed class UpsertPlan
    {
        public List<PlannedRow> Rows { get; } = [];

        public List<string> Problems { get; } = [];

        public List<string> Warnings { get; } = [];
    }
}
