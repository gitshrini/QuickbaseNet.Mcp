using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace QuickbaseNet.Mcp;

/// <summary>Server settings read from <c>QB_*</c> keys.</summary>
public sealed record ServerSettings
{
    /// <summary>Rows returned when <c>QB_MAX_ROWS</c> is not set.</summary>
    public const int DefaultMaxRows = 200;

    /// <summary>Highest value <c>QB_MAX_ROWS</c> accepts.</summary>
    public const int MaxRowsLimit = 5000;

    /// <summary>Realm such as <c>acme</c> or <c>acme.quickbase.com</c>.</summary>
    public required string Realm { get; init; }

    /// <summary>User token, when it comes from configuration rather than a vault.</summary>
    public string? UserToken { get; init; }

    /// <summary>Apps the server may touch.</summary>
    public required IReadOnlySet<string> AllowedApps { get; init; }

    /// <summary>Tables the server may touch. Empty means every table in an allowed app.</summary>
    public IReadOnlySet<string> AllowedTables { get; init; } = new HashSet<string>();

    /// <summary>Read only or read and write.</summary>
    public AccessMode Mode { get; init; } = AccessMode.Read;

    /// <summary>Most rows a tool returns or changes in one call.</summary>
    public int MaxRows { get; init; } = DefaultMaxRows;

    /// <summary>Fields left out of every response.</summary>
    public HiddenFields HiddenFields { get; init; } = HiddenFields.None;

    /// <summary>File path, <c>stdout</c> or <c>stderr</c>. Null turns auditing off.</summary>
    public string? AuditLog { get; init; }

    /// <summary>Reads and validates settings, listing every problem at once.</summary>
    /// <param name="configuration">Source of the <c>QB_*</c> keys.</param>
    /// <param name="requireToken">Whether <c>QB_USER_TOKEN</c> must be set.</param>
    /// <exception cref="SettingsException">One or more settings are missing or invalid.</exception>
    public static ServerSettings Load(IConfiguration configuration, bool requireToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        List<string> problems = [];

        var realm = configuration["QB_REALM"]?.Trim() ?? "";
        if (realm.Length == 0)
        {
            problems.Add("QB_REALM is required, for example acme.quickbase.com.");
        }
        else if (realm.Contains("://", StringComparison.Ordinal) || realm.Contains('/', StringComparison.Ordinal))
        {
            problems.Add($"QB_REALM should be a host name such as acme.quickbase.com, not a URL. Got '{realm}'.");
        }

        var token = configuration["QB_USER_TOKEN"]?.Trim();
        if (requireToken && string.IsNullOrEmpty(token))
        {
            problems.Add("QB_USER_TOKEN is required. Create one under My Preferences > Manage user tokens in Quickbase.");
        }

        var apps = List(configuration["QB_ALLOWED_APPS"]);
        if (apps.Count == 0)
        {
            problems.Add("QB_ALLOWED_APPS is required. List the app IDs the server may use, separated by commas. The app ID is the part after /db/ in the app's URL.");
        }

        foreach (var id in apps.Where(id => !IsDbid(id)))
        {
            problems.Add($"QB_ALLOWED_APPS has '{id}', which is not an app ID.");
        }

        var tables = List(configuration["QB_ALLOWED_TABLES"]);
        foreach (var id in tables.Where(id => !IsDbid(id)))
        {
            problems.Add($"QB_ALLOWED_TABLES has '{id}', which is not a table ID.");
        }

        var mode = AccessMode.Read;
        var modeText = configuration["QB_MODE"]?.Trim();
        if (!string.IsNullOrEmpty(modeText))
        {
            if (string.Equals(modeText, "write", StringComparison.OrdinalIgnoreCase))
            {
                mode = AccessMode.Write;
            }
            else if (!string.Equals(modeText, "read", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"QB_MODE must be read or write. Got '{modeText}'.");
            }
        }

        var maxRows = DefaultMaxRows;
        var maxRowsText = configuration["QB_MAX_ROWS"]?.Trim();
        if (!string.IsNullOrEmpty(maxRowsText))
        {
            if (!int.TryParse(maxRowsText, NumberStyles.None, CultureInfo.InvariantCulture, out maxRows) || maxRows < 1)
            {
                problems.Add($"QB_MAX_ROWS must be a whole number from 1 to {MaxRowsLimit}. Got '{maxRowsText}'.");
            }
            else if (maxRows > MaxRowsLimit)
            {
                problems.Add($"QB_MAX_ROWS is {maxRows} but the limit is {MaxRowsLimit}.");
            }
        }

        var audit = configuration["QB_AUDIT_LOG"]?.Trim();

        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }

        return new ServerSettings
        {
            Realm = realm,
            UserToken = string.IsNullOrEmpty(token) ? null : token,
            AllowedApps = apps.ToHashSet(StringComparer.Ordinal),
            AllowedTables = tables.ToHashSet(StringComparer.Ordinal),
            Mode = mode,
            MaxRows = maxRows,
            HiddenFields = HiddenFields.Parse(configuration["QB_HIDDEN_FIELDS"]),
            AuditLog = string.IsNullOrEmpty(audit) ? null : audit,
        };
    }

    private static List<string> List(string? value) =>
        [.. (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];

    private static bool IsDbid(string id) => id.Length is >= 4 and <= 20 && id.All(char.IsAsciiLetterOrDigit);
}
