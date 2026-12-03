# Security policy

## Supported versions

Only the latest release gets security fixes.

## Reporting a vulnerability

Please do not open a public issue. Use [GitHub private vulnerability reporting](https://github.com/gitshrini/QuickbaseNet.Mcp/security/advisories/new) instead. Include what you found, how to reproduce it and the version you tested.

You should hear back within a week. Once a fix is ready it ships in a patch release and the advisory is published with credit to you, unless you prefer otherwise.

## Scope

Reports about these are especially welcome:

- A way to read hidden fields or tables outside the allowlists.
- A way to apply a change without a valid `change_id` or with someone else's.
- Tokens or field values showing up in logs, audit entries, errors or tool output.
- Bypassing Entra ID roles on the HTTP host.

## Running it safely

- Start in read mode against a sandbox app.
- Create a Quickbase user token for the server alone and assign it only to the apps it needs.
- List sensitive fields in `QB_HIDDEN_FIELDS`.
- On Azure, keep the token in Key Vault and give people the `Quickbase.Read` role unless they need to write.
