using System.Globalization;

namespace QuickbaseNet.Mcp.Http;

/// <summary>Settings that only the HTTP host uses.</summary>
internal sealed record HostSettings
{
    public const string DefaultSecretName = "quickbase-user-token";

    public required string TenantId { get; init; }

    public required string ClientId { get; init; }

    public Uri? KeyVaultUri { get; init; }

    public string SecretName { get; init; } = DefaultSecretName;

    public int RequestsPerMinute { get; init; } = 60;

    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";

    /// <summary>Reads and validates the settings, together with the token rules for <paramref name="server"/>.</summary>
    public static HostSettings Load(IConfiguration configuration, ServerSettings server, bool isDevelopment)
    {
        List<string> problems = [];

        var tenant = configuration["Entra:TenantId"]?.Trim() ?? "";
        if (!Guid.TryParse(tenant, out _))
        {
            problems.Add("Entra:TenantId is required and must be the directory (tenant) ID, a GUID.");
        }

        var client = configuration["Entra:ClientId"]?.Trim() ?? "";
        if (!Guid.TryParse(client, out _))
        {
            problems.Add("Entra:ClientId is required and must be the application (client) ID of the server's app registration, a GUID.");
        }

        Uri? vault = null;
        var vaultText = configuration["QB_KEY_VAULT_URI"]?.Trim();
        if (!string.IsNullOrEmpty(vaultText) && (!Uri.TryCreate(vaultText, UriKind.Absolute, out vault) || vault.Scheme != Uri.UriSchemeHttps))
        {
            problems.Add($"QB_KEY_VAULT_URI must be an https URL such as https://my-vault.vault.azure.net/. Got '{vaultText}'.");
        }

        // The token belongs in Key Vault. A plain setting is only accepted for local runs.
        if (server.UserToken is not null && !isDevelopment)
        {
            problems.Add("QB_USER_TOKEN must not be set outside Development. Store the token in Key Vault and set QB_KEY_VAULT_URI.");
        }
        else if (server.UserToken is not null && vault is not null)
        {
            problems.Add("Set either QB_USER_TOKEN or QB_KEY_VAULT_URI, not both.");
        }
        else if (server.UserToken is null && vault is null && string.IsNullOrEmpty(vaultText))
        {
            problems.Add("QB_KEY_VAULT_URI is required. The server reads the Quickbase user token from that vault with its managed identity.");
        }

        var rate = 60;
        var rateText = configuration["QB_RATE_LIMIT"]?.Trim();
        if (!string.IsNullOrEmpty(rateText) && (!int.TryParse(rateText, NumberStyles.None, CultureInfo.InvariantCulture, out rate) || rate < 1))
        {
            problems.Add($"QB_RATE_LIMIT must be a whole number of requests per minute. Got '{rateText}'.");
        }

        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }

        return new HostSettings
        {
            TenantId = tenant,
            ClientId = client,
            KeyVaultUri = vault,
            SecretName = configuration["QB_USER_TOKEN_SECRET"]?.Trim() is { Length: > 0 } name ? name : DefaultSecretName,
            RequestsPerMinute = rate,
        };
    }
}
