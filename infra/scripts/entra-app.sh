#!/bin/sh
# Creates the Entra app registration the HTTP host validates tokens against, unless
# ENTRA_CLIENT_ID is already set in the azd environment. Needs the Azure CLI signed in
# with rights to create app registrations.
set -eu

existing="$(azd env get-value ENTRA_CLIENT_ID 2>/dev/null || true)"
if [ -n "$existing" ]; then
  echo "Using app registration $existing"
  exit 0
fi

tenant="$(az account show --query tenantId -o tsv)"
name="Quickbase MCP (${AZURE_ENV_NAME})"

echo "Creating app registration '$name'"
app_id="$(az ad app create --display-name "$name" --sign-in-audience AzureADMyOrg --query appId -o tsv)"
object_id="$(az ad app show --id "$app_id" --query id -o tsv)"

read_role="$(cat /proc/sys/kernel/random/uuid 2>/dev/null || uuidgen)"
write_role="$(cat /proc/sys/kernel/random/uuid 2>/dev/null || uuidgen)"
scope="$(cat /proc/sys/kernel/random/uuid 2>/dev/null || uuidgen)"

# Azure CLI and VS Code are pre-authorized so they can get tokens for the API without a consent prompt.
az rest --method PATCH \
  --uri "https://graph.microsoft.com/v1.0/applications/$object_id" \
  --headers "Content-Type=application/json" \
  --body "{
    \"identifierUris\": [\"api://$app_id\"],
    \"api\": {
      \"requestedAccessTokenVersion\": 2,
      \"oauth2PermissionScopes\": [{
        \"id\": \"$scope\",
        \"value\": \"user_impersonation\",
        \"type\": \"User\",
        \"isEnabled\": true,
        \"adminConsentDisplayName\": \"Use the Quickbase MCP server\",
        \"adminConsentDescription\": \"Lets the app call the Quickbase MCP server as the signed-in user.\",
        \"userConsentDisplayName\": \"Use the Quickbase MCP server\",
        \"userConsentDescription\": \"Lets the app call the Quickbase MCP server for you.\"
      }],
      \"preAuthorizedApplications\": [
        { \"appId\": \"04b07795-8ddb-461a-bbee-02f9e1bf7b46\", \"delegatedPermissionIds\": [\"$scope\"] },
        { \"appId\": \"aebc6443-996d-45c2-90f0-388ff96faa56\", \"delegatedPermissionIds\": [\"$scope\"] }
      ]
    },
    \"appRoles\": [
      {
        \"id\": \"$read_role\",
        \"value\": \"Quickbase.Read\",
        \"displayName\": \"Quickbase.Read\",
        \"description\": \"Call the read tools.\",
        \"allowedMemberTypes\": [\"User\", \"Application\"],
        \"isEnabled\": true
      },
      {
        \"id\": \"$write_role\",
        \"value\": \"Quickbase.Write\",
        \"displayName\": \"Quickbase.Write\",
        \"description\": \"Call the read tools plus preview and apply.\",
        \"allowedMemberTypes\": [\"User\", \"Application\"],
        \"isEnabled\": true
      }
    ]
  }"

az ad sp create --id "$app_id" > /dev/null

azd env set ENTRA_TENANT_ID "$tenant"
azd env set ENTRA_CLIENT_ID "$app_id"

echo "Created app registration $app_id."
echo "Assign Quickbase.Read or Quickbase.Write to users under Enterprise applications > $name > Users and groups."
