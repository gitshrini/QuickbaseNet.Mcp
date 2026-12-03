namespace QuickbaseNet.Mcp;

/// <summary>One field as the server sees it.</summary>
/// <param name="Fid">Field ID.</param>
/// <param name="Label">Field label.</param>
/// <param name="Type">Quickbase field type such as <c>text</c> or <c>currency</c>.</param>
/// <param name="Required">Whether Quickbase requires a value.</param>
/// <param name="Unique">Whether values must be unique.</param>
/// <param name="ReadOnly">Whether Quickbase computes the value.</param>
/// <param name="Choices">Allowed values of a multiple-choice field.</param>
/// <param name="Hidden">Whether <c>QB_HIDDEN_FIELDS</c> hides it.</param>
/// <param name="AppearsByDefault">Whether Quickbase shows it on new reports.</param>
public sealed record SchemaField(
    int Fid,
    string Label,
    string Type,
    bool Required,
    bool Unique,
    bool ReadOnly,
    IReadOnlyList<string>? Choices,
    bool Hidden,
    bool AppearsByDefault = false)
{
    /// <summary>How the field can be filtered and written.</summary>
    public FieldKind Kind { get; } = FieldKinds.Of(Type);
}
