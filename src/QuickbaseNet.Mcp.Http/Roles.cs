namespace QuickbaseNet.Mcp.Http;

/// <summary>Entra app roles the server understands.</summary>
internal static class Roles
{
    /// <summary>Can call the read tools.</summary>
    public const string Read = "Quickbase.Read";

    /// <summary>Can call every tool, including preview and apply. Implies read.</summary>
    public const string Write = "Quickbase.Write";

    /// <summary>Policy that admits either role.</summary>
    public const string McpPolicy = "mcp";
}
