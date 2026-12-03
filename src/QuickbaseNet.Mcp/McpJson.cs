using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AuditEntry))]
[JsonSerializable(typeof(PendingChange))]
[JsonSerializable(typeof(FilterInput))]
[JsonSerializable(typeof(SortInput[]))]
[JsonSerializable(typeof(JsonObject[]))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class McpJson : JsonSerializerContext
{
    private static JsonSerializerOptions? s_toolOptions;

    // Tool parameters and results go through the MCP SDK's options, so add this context in front of its resolver.
    // Built on first use because a static initializer here can run before the generated Default is assigned.
    public static JsonSerializerOptions ToolOptions => s_toolOptions ??= new(McpJsonUtilities.DefaultOptions)
    {
        TypeInfoResolver = JsonTypeInfoResolver.Combine(Default, McpJsonUtilities.DefaultOptions.TypeInfoResolver),
    };
}
