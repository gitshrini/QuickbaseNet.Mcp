# Contributing

Thanks for taking the time to help. Bug reports, fixes and new tools are all welcome.

## Layout

| Path | What lives there |
| --- | --- |
| `src/QuickbaseNet.Mcp` | Tools, prompts, resources and the services behind them. Shared by both hosts. |
| `src/QuickbaseNet.Mcp.Stdio` | The `qb-mcp` dotnet tool. |
| `src/QuickbaseNet.Mcp.Http` | ASP.NET Core host for streamable HTTP with Entra ID. |
| `tests/QuickbaseNet.Mcp.Tests` | Unit tests against a fake realm plus end-to-end tests over stdio and HTTP. |
| `infra` | Bicep for Azure Container Apps and the Entra app registration script. |

## Building

You need the .NET 10 SDK.

```sh
dotnet build
dotnet test
```

The build treats warnings as errors. The stdio host is checked for native AOT, so new code in `src/QuickbaseNet.Mcp` has to be trim safe. Run `dotnet publish src/QuickbaseNet.Mcp.Stdio -c Release -r linux-x64` before sending a change that touches serialization.

## Tests

Tests never call a real realm. `Fakes/FakeQuickbase.cs` answers the REST calls the SDK makes and `Fakes/SampleRealm.cs` holds the sample data. Add to them when a tool needs something new.

To try a change against Quickbase, use a sandbox app and the MCP Inspector:

```sh
export QB_REALM=yourrealm.quickbase.com QB_USER_TOKEN=... QB_ALLOWED_APPS=...
npx @modelcontextprotocol/inspector dotnet run --project src/QuickbaseNet.Mcp.Stdio
```

## Adding a tool

1. Add a method to `QuickbaseTools` (read) or `ChangeTools` (write) and wrap the body in `calls.RunAsync` so it is traced and audited.
2. Get the schema from `SchemaCache` before touching a table. That is where the allowlist is enforced.
3. Shape records with `RecordShaper` so hidden fields stay out.
4. Write the description for the model: one or two sentences on when to use the tool.
5. Add unit tests and, if the tool is new, update the tool lists in the end-to-end tests and the README.

## Pull requests

Keep them small and focused. Describe what changed and how you tested it. Add a line under `Unreleased` in `CHANGELOG.md` for anything users would notice.
