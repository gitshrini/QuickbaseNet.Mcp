using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace QuickbaseNet.Mcp.Stdio;

/// <summary>Builds the stdio server.</summary>
internal static class StdioHost
{
    /// <summary>Loads settings and applies the rules that only matter for stdio.</summary>
    public static ServerSettings LoadSettings(IConfiguration configuration)
    {
        var settings = ServerSettings.Load(configuration, requireToken: true);
        return string.Equals(settings.AuditLog, "stdout", StringComparison.OrdinalIgnoreCase)
            ? throw new SettingsException(["QB_AUDIT_LOG=stdout cannot be used with the stdio server because stdout carries the MCP protocol. Use a file path or stderr."])
            : settings;
    }

    /// <summary>Creates a host builder that serves MCP over stdin and stdout, or over the given streams.</summary>
    public static HostApplicationBuilder CreateBuilder(ServerSettings settings, IConfiguration? configuration = null, Stream? input = null, Stream? output = null)
    {
        // The empty builder skips appsettings.json, which would otherwise be read from whatever folder the client starts us in.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        if (configuration is not null)
        {
            builder.Configuration.AddConfiguration(configuration);
        }

        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(Enum.TryParse<LogLevel>(builder.Configuration["QB_LOG_LEVEL"], true, out var level) ? level : LogLevel.Warning);

        var mcp = builder.Services.AddQuickbaseMcp(settings);
        if (input is not null && output is not null)
        {
            mcp.WithStreamServerTransport(input, output);
        }
        else
        {
            mcp.WithStdioServerTransport();
        }

        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry()
                .WithTracing(tracing => tracing
                    .AddSource(McpTelemetry.ActivitySourceName, QuickbaseTelemetry.ActivitySourceName)
                    .AddOtlpExporter())
                .WithMetrics(metrics => metrics
                    .AddMeter(McpTelemetry.MeterName, QuickbaseTelemetry.MeterName)
                    .AddOtlpExporter());
        }

        return builder;
    }
}
