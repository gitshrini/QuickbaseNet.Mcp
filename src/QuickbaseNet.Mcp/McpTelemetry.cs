using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;

namespace QuickbaseNet.Mcp;

/// <summary>Names to pass to OpenTelemetry's <c>AddSource</c> and <c>AddMeter</c>.</summary>
public static class McpTelemetry
{
    /// <summary>Name of the <see cref="ActivitySource"/> that emits one span per tool call.</summary>
    public const string ActivitySourceName = "QuickbaseNet.Mcp";

    /// <summary>Name of the <see cref="System.Diagnostics.Metrics.Meter"/> for tool call metrics.</summary>
    public const string MeterName = "QuickbaseNet.Mcp";

    /// <summary>Version of this build without the commit hash.</summary>
    public static readonly string Version = typeof(McpTelemetry).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    internal static readonly ActivitySource Source = new(ActivitySourceName, Version);

    internal static readonly Meter Meter = new(MeterName, Version);

    internal static readonly Histogram<double> ToolDuration = Meter.CreateHistogram<double>(
        "quickbase.mcp.tool.duration", unit: "s", description: "Duration of MCP tool calls.");

    internal static readonly Counter<long> ToolRows = Meter.CreateCounter<long>(
        "quickbase.mcp.tool.rows", unit: "{record}", description: "Records returned or changed by MCP tool calls.");
}
