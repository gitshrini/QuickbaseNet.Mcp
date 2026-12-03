using System.Text.Json;

namespace QuickbaseNet.Mcp;

/// <summary>One line of the audit log.</summary>
/// <remarks>Holds no field values, so hidden data and tokens can never end up in it.</remarks>
public sealed record AuditEntry
{
    /// <summary>When the call finished.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Caller ID.</summary>
    public required string Caller { get; init; }

    /// <summary>Tool name.</summary>
    public required string Tool { get; init; }

    /// <summary>App ID.</summary>
    public string? App { get; init; }

    /// <summary>Table ID.</summary>
    public string? Table { get; init; }

    /// <summary>Where clause sent to Quickbase.</summary>
    public string? Filter { get; init; }

    /// <summary>Records returned, matched or changed.</summary>
    public int? Rows { get; init; }

    /// <summary>Change ID for previews and applies.</summary>
    public string? ChangeId { get; init; }

    /// <summary><c>ok</c>, <c>rejected</c>, <c>declined</c>, <c>cancelled</c> or <c>error</c>.</summary>
    public required string Outcome { get; init; }

    /// <summary>Error message shown to the model, if any.</summary>
    public string? Error { get; init; }

    /// <summary>Call duration in milliseconds.</summary>
    public double DurationMs { get; init; }
}

/// <summary>Writes audit entries as JSON lines.</summary>
public sealed class AuditLog(TextWriter? writer, bool ownsWriter = false) : IDisposable
{
    private readonly Lock _lock = new();

    /// <summary>Whether entries go anywhere.</summary>
    public bool Enabled => writer is not null;

    /// <summary>Opens the target named by <c>QB_AUDIT_LOG</c>.</summary>
    /// <param name="target">A file path, <c>stdout</c>, <c>stderr</c> or null for no audit log.</param>
    public static AuditLog Open(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return new AuditLog(null);
        }

        if (target.Equals("stdout", StringComparison.OrdinalIgnoreCase))
        {
            return new AuditLog(Console.Out);
        }

        if (target.Equals("stderr", StringComparison.OrdinalIgnoreCase))
        {
            return new AuditLog(Console.Error);
        }

        var path = Path.GetFullPath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        return new AuditLog(new StreamWriter(stream) { AutoFlush = true }, ownsWriter: true);
    }

    /// <summary>Appends one entry.</summary>
    public void Write(AuditEntry entry)
    {
        if (writer is null)
        {
            return;
        }

        var line = JsonSerializer.Serialize(entry, McpJson.Default.AuditEntry);
        lock (_lock)
        {
            writer.WriteLine(line);
            writer.Flush();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (ownsWriter)
        {
            writer?.Dispose();
        }
    }
}
