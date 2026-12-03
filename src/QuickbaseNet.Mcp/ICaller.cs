namespace QuickbaseNet.Mcp;

/// <summary>Who is calling the server, for audit entries and change ownership.</summary>
public interface ICaller
{
    /// <summary>Stable ID such as an Entra object ID.</summary>
    string Id { get; }
}

/// <summary>The local user running the stdio server.</summary>
public sealed class LocalCaller : ICaller
{
    /// <inheritdoc />
    public string Id { get; } = "local:" + Environment.UserName;
}
