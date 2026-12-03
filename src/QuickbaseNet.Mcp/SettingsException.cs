namespace QuickbaseNet.Mcp;

/// <summary>Thrown at startup when settings are missing or invalid.</summary>
public sealed class SettingsException : Exception
{
    /// <summary>Creates an exception with a default message.</summary>
    public SettingsException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public SettingsException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and the error that caused it.</summary>
    public SettingsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an exception that lists every problem found.</summary>
    public SettingsException(IReadOnlyList<string> problems)
        : base("Invalid Quickbase MCP settings:" + string.Concat(problems.Select(p => Environment.NewLine + "  - " + p)))
    {
        Problems = problems;
    }

    /// <summary>Each problem on its own.</summary>
    public IReadOnlyList<string> Problems { get; } = [];
}
