using Microsoft.Extensions.Caching.Memory;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

/// <summary>Allowed apps and their tables, checked on every call.</summary>
public sealed class AppCatalog(QuickbaseClient client, ServerSettings settings, IMemoryCache cache)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Gets an allowed app.</summary>
    public Task<App> GetAppAsync(string appId, CancellationToken cancellationToken)
    {
        RequireApp(appId);
        return cache.GetOrCreateAsync("qb:app:" + appId, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return client.Apps.GetAsync(appId, cancellationToken);
        })!;
    }

    /// <summary>Lists the allowed tables of an allowed app.</summary>
    public async Task<IReadOnlyList<Table>> ListTablesAsync(string appId, CancellationToken cancellationToken)
    {
        RequireApp(appId);
        var tables = await cache.GetOrCreateAsync("qb:tables:" + appId, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return client.Tables.ListAsync(appId, cancellationToken);
        }).ConfigureAwait(false);

        return settings.AllowedTables.Count == 0
            ? tables!
            : [.. tables!.Where(t => settings.AllowedTables.Contains(t.Id))];
    }

    /// <summary>Finds which allowed app a table belongs to.</summary>
    /// <exception cref="McpException">The table is not allowed or not in an allowed app.</exception>
    public async Task<(string AppId, Table Table)> FindTableAsync(string tableId, CancellationToken cancellationToken)
    {
        var id = tableId?.Trim() ?? "";
        if (id.Length == 0)
        {
            throw new McpException("A table ID is required. Call list_tables to find one.");
        }

        if (settings.AllowedTables.Count > 0 && !settings.AllowedTables.Contains(id))
        {
            throw NotAvailable(id);
        }

        foreach (var appId in settings.AllowedApps)
        {
            var match = (await ListTablesAsync(appId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(t => t.Id == id);
            if (match is not null)
            {
                return (appId, match);
            }
        }

        throw NotAvailable(id);
    }

    private void RequireApp(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || !settings.AllowedApps.Contains(appId.Trim()))
        {
            throw new McpException($"App '{appId}' is not available. Allowed apps: {string.Join(", ", settings.AllowedApps)}.");
        }
    }

    // Same message whether the table exists elsewhere or not at all, so the allowlist does not leak table IDs.
    private static McpException NotAvailable(string tableId) =>
        new($"Table '{tableId}' is not available. Call list_tables to see the tables you can use.");
}
