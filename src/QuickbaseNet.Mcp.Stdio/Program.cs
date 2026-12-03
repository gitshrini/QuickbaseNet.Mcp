using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using QuickbaseNet.Mcp;
using QuickbaseNet.Mcp.Stdio;

if (args is ["--version"])
{
    Console.WriteLine(McpTelemetry.Version);
    return 0;
}

var configuration = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args).Build();

ServerSettings settings;
try
{
    settings = StdioHost.LoadSettings(configuration);
}
catch (SettingsException ex)
{
    // Clients such as Claude Desktop show stderr in their MCP logs, which is where people look first.
    await Console.Error.WriteLineAsync(ex.Message);
    return 1;
}

using var host = StdioHost.CreateBuilder(settings, configuration).Build();
await host.RunAsync();
return 0;
