using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickbaseNet.Mcp;

/// <summary>Kind of change waiting for apply.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeKind>))]
public enum ChangeKind
{
    /// <summary>Create or update records.</summary>
    Upsert,

    /// <summary>Delete records.</summary>
    Delete,
}

/// <summary>A previewed change waiting for its apply call.</summary>
public sealed record PendingChange
{
    /// <summary>Change ID handed to the model.</summary>
    public string Id { get; init; } = "";

    /// <summary>Upsert or delete.</summary>
    public required ChangeKind Kind { get; init; }

    /// <summary>Caller who ran the preview. Only they can apply it.</summary>
    public required string Caller { get; init; }

    /// <summary>App the table belongs to.</summary>
    public required string AppId { get; init; }

    /// <summary>Table to change.</summary>
    public required string TableId { get; init; }

    /// <summary>Where clause of a delete.</summary>
    public string? Where { get; init; }

    /// <summary>Records the delete matched at preview time.</summary>
    public int MatchCount { get; init; }

    /// <summary>Fid an upsert merges on.</summary>
    public int? MergeFieldId { get; init; }

    /// <summary>Rows of an upsert, keyed by fid.</summary>
    public IReadOnlyList<Dictionary<int, JsonElement>> Rows { get; init; } = [];

    /// <summary>When the change can no longer be applied.</summary>
    public DateTimeOffset ExpiresAt { get; init; }
}
