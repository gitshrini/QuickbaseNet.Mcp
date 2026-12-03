# Contributing to QuickbaseNet.Mcp

First off, thank you for considering a contribution. Bug reports, fixes, docs and new tools are all welcome.

If you are planning something larger than a small fix, such as a new tool or a change to how writes are approved, please open an issue first so we can agree on the approach.

## Reporting bugs

Open an issue using the bug report template and include:

- the server version (`qb-mcp --version`)
- the host (stdio or HTTP) and the MCP client you are using
- the tool call and the response you got, with tokens and private data removed

If you think you have found a security issue, such as a way around the app allowlist or hidden fields, don't open an issue. Follow [SECURITY.md](SECURITY.md) instead.

## Project layout

| Path | Contents |
| --- | --- |
| `src/QuickbaseNet.Mcp` | Tools, prompts, resources and the services behind them. Shared by both hosts. |
| `src/QuickbaseNet.Mcp.Stdio` | The `qb-mcp` dotnet tool. |
| `src/QuickbaseNet.Mcp.Http` | ASP.NET Core host for streamable HTTP with Entra ID. |
| `tests/QuickbaseNet.Mcp.Tests` | Unit tests against a fake realm, plus end-to-end tests over stdio and HTTP. |
| `infra` | Bicep for Azure Container Apps and the Entra app registration script. |

## Development setup

You will need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
git clone https://github.com/gitshrini/QuickbaseNet.Mcp.git
cd QuickbaseNet.Mcp
dotnet build
dotnet test
```

Warnings are treated as errors. The stdio host is published with native AOT, so code in `src/QuickbaseNet.Mcp` has to be trim safe. If your change touches serialization, run this before you push:

```sh
dotnet publish src/QuickbaseNet.Mcp.Stdio -c Release -r linux-x64
```

### Trying it against Quickbase

The tests never call a real realm. `Fakes/FakeQuickbase.cs` answers the REST calls and `Fakes/SampleRealm.cs` holds the sample data, so extend those when a tool needs something new.

To try a change by hand, point the server at a sandbox app and use the MCP Inspector:

```sh
export QB_REALM=yourrealm.quickbase.com QB_USER_TOKEN=... QB_ALLOWED_APPS=...
npx @modelcontextprotocol/inspector dotnet run --project src/QuickbaseNet.Mcp.Stdio
```

Please use a sandbox app and never a production one.

## Adding a tool

1. Add a method to `QuickbaseTools` for reads or `ChangeTools` for writes, and wrap the body in `calls.RunAsync` so the call is traced and audited.
2. Load the table schema from `SchemaCache` before touching a table. That is where the allowlist is checked.
3. Shape records with `RecordShaper` so hidden fields never reach the client.
4. Write the tool description for the model: one or two sentences on when to use it.
5. Add unit tests. For a new tool, also update the tool lists in the end-to-end tests and the README.

## Submitting a pull request

1. Fork the repo and create a branch from `main`.
2. Make your change and add tests for it.
3. Add a line under "Unreleased" in `CHANGELOG.md` if users would notice the change.
4. Make sure `dotnet build` and `dotnet test` pass.
5. Open the pull request and fill in the template.

Small, focused pull requests are much quicker to review.

## License

By contributing, you agree that your contributions will be licensed under the [MIT License](LICENSE).
