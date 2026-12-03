namespace QuickbaseNet.Mcp;

/// <summary>Whether the server may change data.</summary>
public enum AccessMode
{
    /// <summary>Only read tools are registered.</summary>
    Read,

    /// <summary>Preview and apply tools are registered as well.</summary>
    Write,
}
