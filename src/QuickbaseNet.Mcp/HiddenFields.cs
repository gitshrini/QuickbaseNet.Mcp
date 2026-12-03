using System.Globalization;

namespace QuickbaseNet.Mcp;

/// <summary>Fields that never reach the model, parsed from <c>QB_HIDDEN_FIELDS</c>.</summary>
/// <remarks>
/// Entries are a fid such as <c>12</c>, a label such as <c>SSN</c> or either one scoped to a table,
/// such as <c>bqx7a9k2m.12</c> or <c>bqx7a9k2m.Salary</c>. A bare fid hides that fid in every table.
/// </remarks>
public sealed class HiddenFields
{
    private readonly HashSet<int> _fids = [];
    private readonly HashSet<string> _labels = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string Table, int Fid)> _tableFids = [];
    private readonly HashSet<(string Table, string Label)> _tableLabels = new(TableLabelComparer.Instance);

    private HiddenFields()
    {
    }

    /// <summary>Hides nothing.</summary>
    public static HiddenFields None { get; } = new();

    /// <summary>Whether no field is hidden.</summary>
    public bool IsEmpty => _fids.Count + _labels.Count + _tableFids.Count + _tableLabels.Count == 0;

    /// <summary>Reads a comma separated list.</summary>
    public static HiddenFields Parse(string? value)
    {
        var hidden = new HiddenFields();
        foreach (var entry in (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dot = entry.IndexOf('.', StringComparison.Ordinal);
            var table = dot > 0 && LooksLikeDbid(entry[..dot]) ? entry[..dot] : null;
            var field = table is null ? entry : entry[(dot + 1)..].Trim();

            switch (table, int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out var fid))
            {
                case (null, true):
                    hidden._fids.Add(fid);
                    break;
                case (null, false):
                    hidden._labels.Add(field);
                    break;
                case (_, true):
                    hidden._tableFids.Add((table, fid));
                    break;
                default:
                    hidden._tableLabels.Add((table, field));
                    break;
            }
        }

        return hidden;
    }

    /// <summary>Whether a field must be left out.</summary>
    public bool Matches(string tableId, int fid, string label) =>
        _fids.Contains(fid)
        || _labels.Contains(label)
        || _tableFids.Contains((tableId, fid))
        || _tableLabels.Contains((tableId, label));

    private static bool LooksLikeDbid(string text) => text.Length >= 6 && text.All(char.IsAsciiLetterOrDigit) && !text.All(char.IsAsciiDigit);

    private sealed class TableLabelComparer : IEqualityComparer<(string Table, string Label)>
    {
        public static readonly TableLabelComparer Instance = new();

        public bool Equals((string Table, string Label) x, (string Table, string Label) y) =>
            string.Equals(x.Table, y.Table, StringComparison.Ordinal)
            && string.Equals(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Table, string Label) obj) =>
            HashCode.Combine(obj.Table, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Label));
    }
}
