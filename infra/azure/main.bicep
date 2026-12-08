targetScope = 'resourceGroup'

@description('Регіон ЄС: вимоги захисту персональних даних.')
@allowed(['westeurope', 'northeurope', 'germanywestcentral', 'polandcentral', 'swedencentral'])
param location string = 'westeurope'
@allowed(['staging', 'prod'])
param environmentName string = 'staging'
@description('false — лише інфраструктура й сховище секретів (перший прохід), true — також застосунки.')
param deployApps bool = false
@description('Префікс образів, напр. ghcr.io/owner/football-club.')
param imagePrefix string = ''
param imageTag string = 'latest'
param postgresAdminUser string = 'fcadmin'
@secure()
param postgresAdminPassword string
@description('Читаюча репліка PostgreSQL (лише prod).')
param postgresReadReplica bool = false
@description('Мінімум реплік Ticketing; перед матчем піднімається (runbook match-day).')
@minValue(2)
param ticketingMinReplicas int = 2
param ghcrUser string = ''
param smtpHost string = ''

var suffix = uniqueString(resourceGroup().id)
var name = 'fc-${environmentName}'
var isProd = environmentName == 'prod'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${name}-logs'
  location: location
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30 }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-apps'
  location: location
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'fc${environmentName}${take(suffix, 10)}'
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    enablePurgeProtection: true
  }
}

resource secretsReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, 'secrets-user')
  scope: vault
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
  }
}

resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: '${name}-pg-${suffix}'
  location: location
  sku: { name: isProd ? 'Standard_D4ds_v5' : 'Standard_B2s', tier: isProd ? 'GeneralPurpose' : 'Burstable' }
  properties: {
    version: '17'
    administratorLogin: postgresAdminUser
    administratorLoginPassword: postgresAdminPassword
    storage: { storageSizeGB: 128, autoGrow: 'Enabled' }
    backup: { backupRetentionDays: isProd ? 35 : 7, geoRedundantBackup: isProd ? 'Enabled' : 'Disabled' }
    highAvailability: { mode: isProd ? 'ZoneRedundant' : 'Disabled' }
  }
}

resource maxConnections 'Microsoft.DBforPostgreSQL/flexibleServers/configurations@2024-08-01' = if (isProd) {
  parent: postgres
  name: 'max_connections'
  properties: { value: '800', source: 'user-override' }
}

@batchSize(1)
resource databases 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = [for db in ['identity', 'core', 'ticketing', 'analytics']: {
  parent: postgres
  name: db
}]

resource firewall 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2024-08-01' = {
  parent: postgres
  name: 'azure-services'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

resource replica 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = if (postgresReadReplica) {
  name: '${name}-pg-replica-${suffix}'
  location: location
  sku: { name: 'Standard_D4ds_v5', tier: 'GeneralPurpose' }
  properties: { createMode: 'Replica', sourceServerResourceId: postgres.id }
  dependsOn: [databases]
}

resource redis 'Microsoft.Cache/redisEnterprise@2025-04-01' = {
  name: '${name}-redis-${suffix}'
  location: location
  sku: { name: isProd ? 'Balanced_B5' : 'Balanced_B0' }
  properties: { minimumTlsVersion: '1.2', highAvailability: isProd ? 'Enabled' : 'Disabled' }
}

resource redisDb 'Microsoft.Cache/redisEnterprise/databases@2025-04-01' = {
  parent: redis
  name: 'default'
  properties: { clientProtocol: 'Encrypted', clusteringPolicy: 'NoCluster', evictionPolicy: 'NoEviction', accessKeysAuthentication: 'Enabled' }
}

resource storage 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'fc${environmentName}${take(suffix, 12)}'
  location: location
  sku: { name: isProd ? 'Standard_ZRS' : 'Standard_LRS' }
  kind: 'StorageV2'
  properties: { minimumTlsVersion: 'TLS1_2', allowBlobPublicAccess: false, supportsHttpsTrafficOnly: true }
}

resource containerEnv 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${name}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: { customerId: logs.properties.customerId, sharedKey: logs.listKeys().primarySharedKey }
    }
    zoneRedundant: false
  }
}

module apps 'apps.bicep' = if (deployApps) {
  name: 'apps'
  params: {
    location: location
    environmentId: containerEnv.id
    environmentDomain: containerEnv.properties.defaultDomain
    identityId: identity.id
    vaultUri: vault.properties.vaultUri
    imagePrefix: imagePrefix
    imageTag: imageTag
    ghcrUser: ghcrUser
    smtpHost: smtpHost
    ticketingMinReplicas: ticketingMinReplicas
  }
  dependsOn: [secretsReader, databases, redisDb]
}

output vaultName string = vault.name
output postgresHost string = postgres.properties.fullyQualifiedDomainName
output redisHost string = redis.properties.hostName
output storageAccount string = storage.name
output gatewayUrl string = 'https://gateway.${containerEnv.properties.defaultDomain}'
output staffWebUrl string = 'https://staff-web.${containerEnv.properties.defaultDomain}'
output fanWebUrl string = 'https://fan-web.${containerEnv.properties.defaultDomain}'
