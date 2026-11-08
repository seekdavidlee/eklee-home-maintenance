targetScope = 'resourceGroup'

@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Base name for the Container App and supporting resources.')
@minLength(4)
@maxLength(20)
param appName string = 'home-maintenance'

@description('Globally unique lowercase name for the storage account. Leave empty to derive one from the resource group.')
@maxLength(24)
param storageAccountName string = ''

@description('Public GHCR image, for example ghcr.io/owner/home-maintenance:latest. Leave empty to provision shared infrastructure only.')
param containerImage string = ''

@description('Microsoft Entra tenant ID used by the API and frontend.')
param tenantId string

@description('Client ID of the shared API and frontend app registration.')
param clientId string

@description('Object ID of the only user allowed to access the API.')
param allowedUserObjectId string

@description('Optional API audience. Defaults to the shared app registration scope identifier.')
param apiAudience string = 'api://${clientId}'

@description('Container Apps CPU allocation.')
param containerCpu string = '0.5'

@description('Container Apps memory allocation.')
param containerMemory string = '1Gi'

@description('Minimum number of replicas. Zero enables scale to zero.')
@minValue(0)
param minReplicas int = 0

@description('Maximum number of replicas.')
@minValue(1)
param maxReplicas int = 1

var storageAccountPrefix = take(replace(toLower(appName), '-', ''), 11)
var derivedStorageAccountName = '${storageAccountPrefix}${uniqueString(resourceGroup().id)}'
var effectiveStorageAccountName = empty(storageAccountName) ? derivedStorageAccountName : toLower(storageAccountName)
var containerName = 'maintenance'
var identityName = '${appName}-identity'
var logAnalyticsName = '${appName}-logs'
var environmentName = '${appName}-env'
var containerAppName = appName
var frontendAuthority = '${environment().authentication.loginEndpoint}/${tenantId}'
var frontendApiScope = 'api://${clientId}/access_as_user'
var deployContainerApp = !empty(containerImage)

resource storageAccount 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: effectiveStorageAccountName
  location: location
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowCrossTenantReplication: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    publicNetworkAccess: 'Enabled'
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storageAccount
  name: 'default'
}

resource maintenanceContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: containerName
  properties: {
    publicAccess: 'None'
  }
}

resource maintenanceIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: identityName
  location: location
}

resource storageBlobDataContributorRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, maintenanceIdentity.name, 'storage-blob-data-contributor')
  scope: storageAccount
  properties: {
    principalId: maintenanceIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId(
      'Microsoft.Authorization/roleDefinitions',
      'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
  }
}

resource signedInUserStorageBlobDataContributorRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, allowedUserObjectId, 'signed-in-user-storage-blob-data-contributor')
  scope: storageAccount
  properties: {
    principalId: allowedUserObjectId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId(
      'Microsoft.Authorization/roleDefinitions',
      'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
  }
}

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: logAnalyticsName
  location: location
  properties: {
    retentionInDays: 30
    features: {
      enableLogAccessUsingOnlyResourcePermissions: true
    }
    sku: {
      name: 'PerGB2018'
    }
  }
}

resource containerAppEnvironment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: environmentName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalytics.properties.customerId
        sharedKey: logAnalytics.listKeys().primarySharedKey
      }
    }
  }
}

resource containerApp 'Microsoft.App/containerApps@2024-03-01' = if (deployContainerApp) {
  name: containerAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${maintenanceIdentity.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: containerAppEnvironment.id
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
        traffic: [
          {
            latestRevision: true
            weight: 100
          }
        ]
      }
      activeRevisionsMode: 'Single'
    }
    template: {
      containers: [
        {
          name: 'home-maintenance'
          image: containerImage
          resources: {
            cpu: json(containerCpu)
            memory: containerMemory
          }
          env: [
            {
              name: 'ASPNETCORE_ENVIRONMENT'
              value: 'Production'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: maintenanceIdentity.properties.clientId
            }
            {
              name: 'StorageUri'
              value: storageAccount.properties.primaryEndpoints.blob
            }
            {
              name: 'StorageContainerName'
              value: containerName
            }
            {
              name: 'AzureAd__TenantId'
              value: tenantId
            }
            {
              name: 'AzureAd__ClientId'
              value: clientId
            }
            {
              name: 'AzureAd__Audience'
              value: apiAudience
            }
            {
              name: 'AllowedUserObjectId'
              value: allowedUserObjectId
            }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/healthz'
                port: 8080
                scheme: 'HTTP'
              }
              initialDelaySeconds: 10
              periodSeconds: 30
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
      }
    }
  }
  dependsOn: [
    storageBlobDataContributorRole
    maintenanceContainer
  ]
}

var containerAppFqdn = containerApp.?properties.?configuration.?ingress.?fqdn ?? ''

output containerAppUrl string = empty(containerAppFqdn)
  ? ''
  : 'https://${containerAppFqdn}'
output storageAccountName string = storageAccount.name
output managedIdentityClientId string = maintenanceIdentity.properties.clientId
output frontendBuildAuthority string = frontendAuthority
output frontendBuildClientId string = clientId
output frontendBuildApiScope string = frontendApiScope
