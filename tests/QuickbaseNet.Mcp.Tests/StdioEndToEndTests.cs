using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using QuickbaseNet.Mcp.Stdio;
using QuickbaseNet.Mcp.Tests.Fakes;

namespace QuickbaseNet.Mcp.Tests;

public sealed class StdioEndToEndTests : IAsyncDisposable
{
    private readonly Pipe _clientToServer = new();
    private readonly Pipe _serverToClient = new();
    private readonly FakeQuickbase _realm = SampleRealm.Create();
    private IHost? _host;
    private McpClient? _client;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Read_mode_lists_only_read_tools()
    {
        var client = await StartAsync("read");

        var tools = await client.ListToolsAsync(cancellationToken: Ct);

        Assert.Equal(["count_records", "describe_table", "get_app", "get_file", "list_tables", "query_records", "run_report"], tools.Select(t => t.Name).Order());
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
    }

    [Fact]
    public async Task Write_mode_adds_preview_and_apply_tools()
    {
        var client = await StartAsync("write");

        var tools = await client.ListToolsAsync(cancellationToken: Ct);

        Assert.Equal(13, tools.Count);
        Assert.True(tools.Single(t => t.Name == "apply_delete").ProtocolTool.Annotations?.DestructiveHint);
    }

    [Fact]
    public async Task Calls_tools_with_structured_filters()
    {
        var client = await StartAsync("read");

        var result = await client.CallToolAsync("query_records", new Dictionary<string, object?>
        {
            ["table"] = SampleRealm.Projects,
            ["fields"] = JsonElement.Parse("""["Name", "Spent"]"""),
            ["filter"] = JsonElement.Parse("""{"match": "all", "conditions": [{"field": "Spent", "operator": "greater_than", "value": 1400}]}"""),
            ["sort"] = JsonElement.Parse("""[{"field": "Spent", "order": "desc"}]"""),
        }, cancellationToken: Ct);

        Assert.NotEqual(true, result.IsError);
        var body = JsonNode.Parse(Text(result))!;
        Assert.Equal("Returned 3 of 3 records.", body["summary"]!.GetValue<string>());
        Assert.Equal("Skylab", body["records"]![0]!["Name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Tool_errors_come_back_as_error_results_the_model_can_read()
    {
        var client = await StartAsync("read");

        var result = await client.CallToolAsync("count_records", new Dictionary<string, object?>
        {
            ["table"] = SampleRealm.Projects,
            ["filter"] = JsonElement.Parse("""{"conditions": [{"field": "Stauts", "operator": "equals", "value": "Open"}]}"""),
        }, cancellationToken: Ct);

        Assert.True(result.IsError);
        Assert.StartsWith("An error occurred invoking 'count_records': Unknown field 'Stauts' in table Projects. Closest labels: 'Status'", Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Schemas_are_listed_and_read_as_resources()
    {
        var client = await StartAsync("read");

        var resources = await client.ListResourcesAsync(cancellationToken: Ct);
        var schema = await client.ReadResourceAsync($"quickbase://{SampleRealm.AppId}/{SampleRealm.Projects}/schema", cancellationToken: Ct);

        Assert.Equal(["quickbase://bqprojapp/bqprojects/schema", "quickbase://bqprojapp/bqtasks01/schema"], resources.Select(r => r.Uri));
        var json = JsonNode.Parse(Assert.IsType<TextResourceContents>(schema.Contents.Single()).Text)!;
        Assert.Equal("Projects", json["name"]!.GetValue<string>());
        Assert.DoesNotContain("Salary", json.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resource_list_is_empty_when_Quickbase_refuses_the_app()
    {
        _realm.Tables.Clear();
        var client = await StartAsync("read");

        var resources = await client.ListResourcesAsync(cancellationToken: Ct);

        Assert.Empty(resources);
    }

    [Fact]
    public async Task Prompts_are_listed_and_filled_in()
    {
        var client = await StartAsync("read");

        var prompts = await client.ListPromptsAsync(cancellationToken: Ct);
        var stale = await client.GetPromptAsync("find_stale_records", new Dictionary<string, object?> { ["table"] = SampleRealm.Projects, ["days"] = 45 }, cancellationToken: Ct);

        Assert.Equal(["data_quality_check", "explore_table", "find_stale_records"], prompts.Select(p => p.Name).Order());
        var text = Assert.IsType<TextContentBlock>(stale.Messages.Single().Content).Text;
        Assert.Contains("nobody has modified in 45 days", text, StringComparison.Ordinal);
        Assert.Contains(SampleRealm.Projects, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("decline", 5)]
    [InlineData("accept", 2)]
    public async Task Apply_delete_asks_the_user_when_the_client_supports_elicitation(string answer, int remaining)
    {
        string? asked = null;
        var client = await StartAsync("write", (request, _) =>
        {
            asked = request?.Message;
            return ValueTask.FromResult(new ElicitResult
            {
                Action = answer,
                Content = answer == "accept" ? new Dictionary<string, JsonElement> { ["confirm"] = JsonElement.Parse("true") } : null,
            });
        });

        var preview = JsonNode.Parse(Text(await client.CallToolAsync("preview_delete", new Dictionary<string, object?>
        {
            ["table"] = SampleRealm.Projects,
            ["filter"] = JsonElement.Parse("""{"conditions": [{"field": "Status", "operator": "equals", "value": "Open"}]}"""),
        }, cancellationToken: Ct)))!;
        var applied = await client.CallToolAsync("apply_delete", new Dictionary<string, object?> { ["changeId"] = preview["change_id"]!.GetValue<string>() }, cancellationToken: Ct);

        Assert.Equal("Delete 3 records from Projects? This cannot be undone.", asked);
        Assert.Equal(remaining, _realm.Records[SampleRealm.Projects].Count);
        Assert.Contains(answer == "accept" ? "Deleted 3 records" : "The user declined", Text(applied), StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        await _clientToServer.Writer.CompleteAsync();
        if (_host is not null)
        {
            await _host.StopAsync(CancellationToken.None);
            _host.Dispose();
        }
    }

    private async Task<McpClient> StartAsync(string mode, Func<ElicitRequestParams?, CancellationToken, ValueTask<ElicitResult>>? elicit = null)
    {
        var settings = Harness.Load(new() { ["QB_MODE"] = mode });
        var builder = StdioHost.CreateBuilder(settings, input: _clientToServer.Reader.AsStream(), output: _serverToClient.Writer.AsStream());
        builder.Services.AddTransient(_ => _realm.CreateClient());
        _host = builder.Build();
        await _host.StartAsync(Ct);

        var options = new McpClientOptions();
        if (elicit is not null)
        {
            options.Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new() } };
            options.Handlers.ElicitationHandler = elicit;
        }

        _client = await McpClient.CreateAsync(
            new StreamClientTransport(_clientToServer.Writer.AsStream(), _serverToClient.Reader.AsStream()),
            options,
            cancellationToken: Ct);
        return _client;
    }

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(result.Content.Single()).Text;
}
