using Azure.Security.KeyVault.Secrets;

namespace QuickbaseNet.Mcp.Http;

/// <summary>Reads the Quickbase user token from Key Vault and keeps it for a few minutes.</summary>
/// <remarks>Rotating the secret takes effect within <see cref="Lifetime"/> without a restart.</remarks>
internal sealed class VaultToken(SecretClient secrets, string secretName, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private QuickbaseToken? _token;
    private DateTimeOffset _expires;

    public async ValueTask<QuickbaseToken> GetAsync(CancellationToken cancellationToken)
    {
        if (_token is { } cached && time.GetUtcNow() < _expires)
        {
            return cached;
        }

        await _refresh.WaitAsync(cancellationToken);
        try
        {
            if (_token is null || time.GetUtcNow() >= _expires)
            {
                KeyVaultSecret secret = await secrets.GetSecretAsync(secretName, cancellationToken: cancellationToken);
                _token = QuickbaseToken.User(secret.Value);
                _expires = time.GetUtcNow() + Lifetime;
            }

            return _token;
        }
        finally
        {
            _refresh.Release();
        }
    }

    public void Dispose() => _refresh.Dispose();
}
