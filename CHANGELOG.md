# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.2.0] - 2026-12-18

### Added

- `get_file` reads a file attachment, as text for text files and base64 otherwise, up to 1 MB.
- `preview_attach_file` and `apply_attach_file` add a file to a record as a new version, with the same preview and change_id flow as other writes.

### Changed

- Updated QuickbaseDotNet and QuickbaseDotNet.Extensions.DependencyInjection to 0.3.0. Creates are no longer retried after a 502, 503 or 504, requests are paced to Quickbase's 100 per 10 seconds, and dropped connections are retried for reads.
- When a later batch of `apply_upsert` fails, the result lists the rows already saved and the rows to send again instead of reporting the whole change as failed.

## [0.1.2] - 2026-12-15

### Changed

- Updated QuickbaseDotNet and QuickbaseDotNet.Extensions.DependencyInjection to 0.2.0.

### Security

- Updated the 10.0.x ASP.NET Core and Microsoft.Extensions packages to 10.0.16, which brings in System.Text.Json 10.0.16 (CVE-2026-128145, GHSA-jhxf-6qff-p2jg), and pinned the transitive Microsoft.Bcl.Cryptography to 10.0.16.

## [0.1.1] - 2026-12-03

### Fixed

- `resources/list` no longer fails when Quickbase refuses one of the allowed apps. That app is left out and a warning is logged.

## [0.1.0] - 2026-12-03

### Added

- Stdio server packaged as the `QuickbaseDotNet.Mcp` dotnet tool (`qb-mcp`), runnable with `dnx QuickbaseDotNet.Mcp`.
- HTTP host with stateless streamable HTTP, Entra ID bearer auth with `Quickbase.Read` and `Quickbase.Write` roles, Key Vault token through managed identity and per-caller rate limiting.
- Tools: `get_app`, `list_tables`, `describe_table`, `query_records`, `count_records`, `run_report`, `preview_upsert`, `apply_upsert`, `preview_delete` and `apply_delete`.
- Structured filters with label resolution, typo suggestions and operator checks by field type.
- App and table allowlists, hidden fields, row caps and two-step writes with `change_id`.
- Delete confirmation through MCP elicitation when the client supports it.
- JSON lines audit log.
- Table schemas as MCP resources and the `explore_table`, `find_stale_records` and `data_quality_check` prompts.
- OpenTelemetry traces and metrics per tool call, with the Azure Monitor exporter in the HTTP host.
- Dockerfile, Bicep and `azure.yaml` for Azure Container Apps.

[Unreleased]: https://github.com/gitshrini/QuickbaseNet.Mcp/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/gitshrini/QuickbaseNet.Mcp/compare/v0.1.2...v0.2.0
[0.1.2]: https://github.com/gitshrini/QuickbaseNet.Mcp/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/gitshrini/QuickbaseNet.Mcp/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/gitshrini/QuickbaseNet.Mcp/releases/tag/v0.1.0
