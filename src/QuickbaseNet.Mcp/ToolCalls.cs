using System.Diagnostics;
using System.Net;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

/// <summary>Facts about one tool call, filled in by the tool and written to the audit log.</summary>
public sealed class ToolCall(string tool)
{
    /// <summary>Tool name.</summary>
    public string Tool { get; } = tool;

    /// <summary>App ID.</summary>
    public string? App { get; set; }

    /// <summary>Table ID.</summary>
    public string? Table { get; set; }

    /// <summary>Where clause sent to Quickbase.</summary>
    public string? Filter { get; set; }

    /// <summary>Records returned, matched or changed.</summary>
    public int? Rows { get; set; }

    /// <summary>Change ID.</summary>
    public string? ChangeId { get; set; }

    /// <summary>Outcome when the tool returns normally. Defaults to <c>ok</c>.</summary>
    public string Outcome { get; set; } = "ok";
}

/// <summary>Runs tool bodies with tracing, metrics, error mapping and audit logging.</summary>
public sealed class ToolCalls(AuditLog audit, ICaller caller, TimeProvider time)
{
    /// <summary>Caller ID for this call.</summary>
    public string CallerId => caller.Id;

    /// <summary>Runs a tool body.</summary>
    public async Task<T> RunAsync<T>(string tool, Func<ToolCall, Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var call = new ToolCall(tool);
        using var activity = McpTelemetry.Source.StartActivity("mcp.tool " + tool);
        var started = time.GetTimestamp();
        string? error = null;

        try
        {
            return await body(call).ConfigureAwait(false);
        }
        catch (McpException ex)
        {
            call.Outcome = "rejected";
            error = ex.Message;
            throw;
        }
        catch (QuickbaseException ex)
        {
            call.Outcome = "error";
            error = Describe(ex);
            throw new McpException(error, ex);
        }
        catch (OperationCanceledException)
        {
            call.Outcome = "cancelled";
            throw;
        }
        catch (Exception ex)
        {
            call.Outcome = "error";
            error = ex.GetType().Name;
            throw;
        }
        finally
        {
            var elapsed = time.GetElapsedTime(started);
            TagList tags = new() { { "mcp.tool.name", tool }, { "quickbase.table", call.Table }, { "outcome", call.Outcome } };
            McpTelemetry.ToolDuration.Record(elapsed.TotalSeconds, tags);
            if (call.Rows is { } rows)
            {
                McpTelemetry.ToolRows.Add(rows, tags);
            }

            if (activity is not null)
            {
                activity.SetTag("mcp.tool.name", tool);
                activity.SetTag("quickbase.app", call.App);
                activity.SetTag("quickbase.table", call.Table);
                activity.SetTag("quickbase.rows", call.Rows);
                activity.SetTag("outcome", call.Outcome);
                if (error is not null)
                {
                    activity.SetStatus(ActivityStatusCode.Error, error);
                }
            }

            audit.Write(new AuditEntry
            {
                Timestamp = time.GetUtcNow(),
                Caller = caller.Id,
                Tool = tool,
                App = call.App,
                Table = call.Table,
                Filter = call.Filter,
                Rows = call.Rows,
                ChangeId = call.ChangeId,
                Outcome = call.Outcome,
                Error = error,
                DurationMs = Math.Round(elapsed.TotalMilliseconds, 1),
            });
        }
    }

    // The message and description only. The raw body can echo request data back, so it never reaches the model.
    private static string Describe(QuickbaseException ex) => ex.StatusCode switch
    {
        HttpStatusCode.Unauthorized => "Quickbase rejected the user token. Check QB_USER_TOKEN and that it is assigned to this app.",
        HttpStatusCode.Forbidden => "The Quickbase user behind the token is not allowed to do this in this app.",
        HttpStatusCode.NotFound => "Quickbase could not find that app, table, report or record. " + ex.Description,
        _ => ex.Message,
    } + (ex.RequestId is null ? "" : $" (QB-API-RAY {ex.RequestId})");
}
