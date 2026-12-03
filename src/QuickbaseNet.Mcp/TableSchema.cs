using System.Globalization;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

/// <summary>Fields of one table with hidden fields marked.</summary>
public sealed class TableSchema
{
    private readonly Dictionary<int, SchemaField> _byFid;
    private readonly Dictionary<string, SchemaField> _byLabel;

    /// <summary>Creates a schema.</summary>
    public TableSchema(string appId, string tableId, string name, int keyFieldId, IReadOnlyList<SchemaField> fields)
    {
        AppId = appId;
        TableId = tableId;
        Name = name;
        KeyFieldId = keyFieldId;
        Fields = fields;
        Visible = [.. fields.Where(f => !f.Hidden)];
        _byFid = Visible.ToDictionary(f => f.Fid);
        _byLabel = Visible.DistinctBy(f => f.Label, StringComparer.OrdinalIgnoreCase).ToDictionary(f => f.Label, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>App the table belongs to.</summary>
    public string AppId { get; }

    /// <summary>Table ID.</summary>
    public string TableId { get; }

    /// <summary>Table name.</summary>
    public string Name { get; }

    /// <summary>Fid upserts merge on when no merge field is given.</summary>
    public int KeyFieldId { get; }

    /// <summary>Every field, hidden ones included.</summary>
    public IReadOnlyList<SchemaField> Fields { get; }

    /// <summary>Fields the model may see.</summary>
    public IReadOnlyList<SchemaField> Visible { get; }

    /// <summary>Finds a visible field by fid.</summary>
    public SchemaField? Find(int fid) => _byFid.GetValueOrDefault(fid);

    /// <summary>Finds a visible field by fid or label.</summary>
    /// <exception cref="McpException">No visible field matches. The message lists the closest labels.</exception>
    public SchemaField Resolve(string field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var text = field.Trim();

        if (_byLabel.TryGetValue(text, out var byLabel))
        {
            return byLabel;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var fid) && _byFid.TryGetValue(fid, out var byFid))
        {
            return byFid;
        }

        // Hidden fields get the same answer as fields that do not exist, so the model cannot learn they are there.
        throw new McpException($"Unknown field '{text}' in table {Name}. Closest labels: {string.Join(", ", Closest(text).Select(l => "'" + l + "'"))}. Call describe_table for the full list.");
    }

    /// <summary>Visible labels closest to a misspelled one, best first.</summary>
    public IReadOnlyList<string> Closest(string label, int count = 3)
    {
        var wanted = label.Trim().ToUpperInvariant();
        return [.. Visible
            .Select(f => (f.Label, Score: Distance(wanted, f.Label.ToUpperInvariant()) - (f.Label.Contains(label.Trim(), StringComparison.OrdinalIgnoreCase) ? 100 : 0)))
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .Select(x => x.Label)];
    }

    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
