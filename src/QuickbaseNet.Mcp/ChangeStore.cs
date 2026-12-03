using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

/// <summary>Holds previewed changes until they are applied or expire.</summary>
/// <remarks>Backed by <see cref="IDistributedCache"/> so an HTTP host with several replicas can share it through Redis.</remarks>
public sealed class ChangeStore(IDistributedCache cache, TimeProvider time) : IDisposable
{
    /// <summary>How long a change ID stays valid.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _take = new(1, 1);

    /// <summary>Stores a change and returns it with its ID and expiry set.</summary>
    public async Task<PendingChange> AddAsync(PendingChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var stored = change with
        {
            Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)),
            ExpiresAt = time.GetUtcNow() + Lifetime,
        };

        await cache.SetAsync(
            Key(stored.Id),
            JsonSerializer.SerializeToUtf8Bytes(stored, McpJson.Default.PendingChange),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime },
            cancellationToken).ConfigureAwait(false);

        return stored;
    }

    /// <summary>Removes a change so it can be applied once.</summary>
    /// <exception cref="McpException">The ID is unknown, expired, already used, of another kind or owned by another caller.</exception>
    public async Task<PendingChange> TakeAsync(string changeId, ChangeKind kind, string caller, CancellationToken cancellationToken)
    {
        var id = changeId?.Trim() ?? "";
        var preview = kind == ChangeKind.Upsert ? "preview_upsert" : "preview_delete";

        // Serialized so two apply calls racing on one ID cannot both see it before either removes it.
        await _take.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bytes = id.Length == 24 ? await cache.GetAsync(Key(id), cancellationToken).ConfigureAwait(false) : null;
            if (bytes is null)
            {
                var used = id.Length == 24 && await cache.GetAsync(UsedKey(id), cancellationToken).ConfigureAwait(false) is not null;
                throw new McpException(used
                    ? $"change_id {id} was already applied. Run {preview} again to make a new one."
                    : $"change_id {id} is unknown or expired. Run {preview} again to get a new one.");
            }

            var change = JsonSerializer.Deserialize(bytes, McpJson.Default.PendingChange)!;

            // Another caller's ID gets the unknown answer so IDs cannot be probed.
            if (!string.Equals(change.Caller, caller, StringComparison.Ordinal))
            {
                throw new McpException($"change_id {id} is unknown or expired. Run {preview} again to get a new one.");
            }

            if (change.Kind != kind)
            {
                throw new McpException($"change_id {id} is for a {change.Kind.ToString().ToLowerInvariant()}. Call apply_{change.Kind.ToString().ToLowerInvariant()} with it.");
            }

            await cache.RemoveAsync(Key(id), cancellationToken).ConfigureAwait(false);
            if (time.GetUtcNow() >= change.ExpiresAt)
            {
                throw new McpException($"change_id {id} expired at {change.ExpiresAt:u}. Run {preview} again to get a new one.");
            }

            await cache.SetAsync(UsedKey(id), [1], new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime * 2 }, cancellationToken).ConfigureAwait(false);
            return change;
        }
        finally
        {
            _take.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _take.Dispose();

    private static string Key(string id) => "qb:change:" + id;

    private static string UsedKey(string id) => "qb:change-used:" + id;
}
