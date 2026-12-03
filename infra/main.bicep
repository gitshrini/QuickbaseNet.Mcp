targetScope = 'subscription'

@minLength(1)
@maxLength(64)
@description('Name of the azd environment. Used to name the resource group and resources.')
param environmentName string

@minLength(1)
@description('Azure region for every resource.')
param location string

@description('Object ID of the user running azd. Gets permission to set the Quickbase token secret.')
param principalId string = ''

@description('Directory (tenant) ID that issues tokens for the server.')
param entraTenantId string = tenant().tenantId

@description('Application (client) ID of the server\'s Entra app registration.')
param entraClientId string

@description('Quickbase realm, such as acme.quickbase.com.')
param quickbaseRealm string

@description('Comma separated app IDs the server may use.')
param quickbaseAllowedApps string

@description('Optional comma separated table IDs that narrow the allowed apps.')
param quickbaseAllowedTables string = ''

@allowed(['read', 'write'])
@description('read registers read tools only. write adds preview and apply tools.')
param quickbaseMode string = 'read'

@description('Most rows a tool returns or changes in one call.')
param quickbaseMaxRows string = '200'

@description('Fields never returned to the model, by fid or label.')
param quickbaseHiddenFields string = ''

@secure()
@description('Quickbase user token. Leave empty to set the Key Vault secret yourself after provisioning.')
param quickbaseUserToken string = ''

var tags = { 'azd-env-name': environmentName }
var token = toLower(uniqueString(subscription().id, environmentName, location))

resource group 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-${environmentName}'
  location: location
  tags: tags
}

module resources 'resources.bicep' = {
  name: 'resources'
  scope: group
  params: {
    location: location
    tags: tags
    token: token
    principalId: principalId
    entraTenantId: entraTenantId
    entraClientId: entraClientId
    quickbaseRealm: quickbaseRealm
    quickbaseAllowedApps: quickbaseAllowedApps
    quickbaseAllowedTables: quickbaseAllowedTables
    quickbaseMode: quickbaseMode
    quickbaseMaxRows: quickbaseMaxRows
    quickbaseHiddenFields: quickbaseHiddenFields
    quickbaseUserToken: quickbaseUserToken
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_CONTAINER_REGISTRY_ENDPOINT string = resources.outputs.registryEndpoint
output AZURE_KEY_VAULT_NAME string = resources.outputs.keyVaultName
output MCP_URL string = '${resources.outputs.appUrl}/mcp'
