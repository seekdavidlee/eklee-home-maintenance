@description('Azure region.')
param location string

@description('Resource prefix.')
@minLength(3)
@maxLength(10)
param prefix string

@description('Public image pinned by digest.')
param containerImage string

@description('Unique deployment revision suffix.')
param revisionSuffix string

@description('Entra tenant ID.')
param tenantId string

@description('API client ID.')
param apiClientId string

@description('SPA client ID.')
param spaClientId string

@description('Allowed user object ID.')
param allowedUserObjectId string

@description('Optional custom subdomain.')
param customDomainName string = ''

@description('Whether to create additional maintainer targets.')
param maintainerTargets bool = false

@description('Release custom subdomain.')
param releaseDomainName string = ''

@description('Branch custom subdomain.')
param branchDomainName string = ''

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' = {
  name: 'hm${uniqueString(resourceGroup().id)}'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    allowSharedKeyAccess: true
  }
}

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2025-06-01' = {
  parent: storageAccount
  name: 'default'
  properties: { shareDeleteRetentionPolicy: { enabled: true, days: 7 } }
}

resource fileShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2025-06-01' = {
  parent: fileService
  name: 'sqlite'
  properties: { enabledProtocols: 'SMB', shareQuota: 10 }
}

resource logAnalyticsWorkspace 'Microsoft.OperationalInsights/workspaces@2025-07-01' = {
  name: '${prefix}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource applicationInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${prefix}-insights'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalyticsWorkspace.id
    RetentionInDays: 30
    IngestionMode: 'LogAnalytics'
    DisableIpMasking: false
  }
}

var applicationInsightsTables = [
  'AppAvailabilityResults'
  'AppBrowserTimings'
  'AppDependencies'
  'AppEvents'
  'AppExceptions'
  'AppMetrics'
  'AppPageViews'
  'AppPerformanceCounters'
  'AppRequests'
  'AppTraces'
]

resource telemetryTables 'Microsoft.OperationalInsights/workspaces/tables@2025-07-01' = [for table in applicationInsightsTables: {
  parent: logAnalyticsWorkspace
  name: table
  properties: {
    retentionInDays: 30
    totalRetentionInDays: 30
  }
  dependsOn: [applicationInsights]
}]

resource managedEnvironment 'Microsoft.App/managedEnvironments@2025-07-01' = {
  name: '${prefix}-environment'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalyticsWorkspace.properties.customerId
        sharedKey: logAnalyticsWorkspace.listKeys().primarySharedKey
      }
    }
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
  }
}

resource environmentStorage 'Microsoft.App/managedEnvironments/storages@2025-07-01' = {
  parent: managedEnvironment
  name: 'sqlite'
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccount.listKeys().keys[0].value
      shareName: fileShare.name
      accessMode: 'ReadWrite'
    }
  }
}

var appHost = '${prefix}-app.${managedEnvironment.properties.defaultDomain}'
var redirectHost = empty(customDomainName) ? appHost : customDomainName

resource containerApp 'Microsoft.App/containerApps@2025-07-01' = {
  name: '${prefix}-app'
  location: location
  properties: {
    managedEnvironmentId: managedEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Multiple'
      ingress: {
        external: true
        targetPort: 8080
        allowInsecure: false
        transport: 'auto'
        traffic: [{ latestRevision: true, weight: 100 }]
      }
    }
    template: {
      revisionSuffix: revisionSuffix
      scale: { minReplicas: 1, maxReplicas: 1 }
      containers: [{
        name: 'home-maintenance'
        image: containerImage
        resources: { cpu: json('0.5'), memory: '1Gi' }
        env: [
          { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: applicationInsights.properties.ConnectionString }
          { name: 'Logging__ApplicationInsights__LogLevel__Eklee.HomeMaintenance', value: 'Information' }
          { name: 'ConnectionStrings__HomeMaintenance', value: 'Data Source=/data/home-maintenance.db;Foreign Keys=True' }
          { name: 'Entra__TenantId', value: tenantId }
          { name: 'Entra__Audience', value: apiClientId }
          { name: 'Entra__AllowedUserObjectId', value: allowedUserObjectId }
          { name: 'Entra__RequiredScope', value: 'access_as_user' }
          { name: 'AllowedHosts', value: empty(customDomainName) ? appHost : '${appHost};${customDomainName}' }
          { name: 'VITE_AZURE_AD_CLIENT_ID', value: spaClientId }
          { name: 'VITE_AZURE_AD_AUTHORITY', value: '${environment().authentication.loginEndpoint}${tenantId}' }
          { name: 'VITE_AZURE_AD_REDIRECT_URI', value: 'https://${redirectHost}' }
          { name: 'VITE_API_SCOPE', value: 'api://${apiClientId}/access_as_user' }
        ]
        volumeMounts: [{ volumeName: 'sqlite', mountPath: '/data' }]
        probes: [{
          type: 'Readiness'
          httpGet: { path: '/api/health', port: 8080, httpHeaders: [{ name: 'Host', value: appHost }] }
          initialDelaySeconds: 10
          periodSeconds: 10
        }]
      }]
      volumes: [{ name: 'sqlite', storageName: environmentStorage.name, storageType: 'AzureFile', mountOptions: 'nobrl' }]
    }
  }
}

output containerAppName string = containerApp.name
output appUrl string = 'https://${containerApp.properties.configuration.ingress.fqdn}'

var additionalTargets = maintainerTargets ? [
  { name: 'release', domain: releaseDomainName }
  { name: 'branch', domain: branchDomainName }
] : []

resource additionalShares 'Microsoft.Storage/storageAccounts/fileServices/shares@2025-06-01' = [for target in additionalTargets: {
  parent: fileService
  name: 'sqlite-${target.name}'
  properties: { enabledProtocols: 'SMB', shareQuota: 10 }
}]

resource additionalStorage 'Microsoft.App/managedEnvironments/storages@2025-07-01' = [for (target, index) in additionalTargets: {
  parent: managedEnvironment
  name: 'sqlite-${target.name}'
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccount.listKeys().keys[0].value
      shareName: additionalShares[index].name
      accessMode: 'ReadWrite'
    }
  }
}]

resource additionalApps 'Microsoft.App/containerApps@2025-07-01' = [for (target, index) in additionalTargets: {
  name: '${prefix}-${target.name}-app'
  location: location
  properties: {
    managedEnvironmentId: managedEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Multiple'
      ingress: {
        external: true
        targetPort: 8080
        allowInsecure: false
        transport: 'auto'
        traffic: [{ latestRevision: true, weight: 100 }]
      }
    }
    template: {
      revisionSuffix: revisionSuffix
      scale: { minReplicas: 1, maxReplicas: 1 }
      containers: [{
        name: 'home-maintenance'
        image: containerImage
        resources: { cpu: json('0.5'), memory: '1Gi' }
        env: [
          { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: applicationInsights.properties.ConnectionString }
          { name: 'Logging__ApplicationInsights__LogLevel__Eklee.HomeMaintenance', value: 'Information' }
          { name: 'ConnectionStrings__HomeMaintenance', value: 'Data Source=/data/home-maintenance.db;Foreign Keys=True' }
          { name: 'Entra__TenantId', value: tenantId }
          { name: 'Entra__Audience', value: apiClientId }
          { name: 'Entra__AllowedUserObjectId', value: allowedUserObjectId }
          { name: 'Entra__RequiredScope', value: 'access_as_user' }
          { name: 'AllowedHosts', value: empty(target.domain) ? '${prefix}-${target.name}-app.${managedEnvironment.properties.defaultDomain}' : '${prefix}-${target.name}-app.${managedEnvironment.properties.defaultDomain};${target.domain}' }
          { name: 'VITE_AZURE_AD_CLIENT_ID', value: spaClientId }
          { name: 'VITE_AZURE_AD_AUTHORITY', value: '${environment().authentication.loginEndpoint}${tenantId}' }
          { name: 'VITE_AZURE_AD_REDIRECT_URI', value: empty(target.domain) ? 'https://${prefix}-${target.name}-app.${managedEnvironment.properties.defaultDomain}' : 'https://${target.domain}' }
          { name: 'VITE_API_SCOPE', value: 'api://${apiClientId}/access_as_user' }
        ]
        volumeMounts: [{ volumeName: 'sqlite', mountPath: '/data' }]
        probes: [{
          type: 'Readiness'
          httpGet: { path: '/api/health', port: 8080, httpHeaders: [{ name: 'Host', value: '${prefix}-${target.name}-app.${managedEnvironment.properties.defaultDomain}' }] }
          initialDelaySeconds: 10
          periodSeconds: 10
        }]
      }]
      volumes: [{ name: 'sqlite', storageName: additionalStorage[index].name, storageType: 'AzureFile', mountOptions: 'nobrl' }]
    }
  }
}]

output releaseContainerAppName string = maintainerTargets ? additionalApps[0].name : ''
output releaseAppUrl string = maintainerTargets ? 'https://${additionalApps[0].properties.configuration.ingress.fqdn}' : ''
output branchContainerAppName string = maintainerTargets ? additionalApps[1].name : ''
output branchAppUrl string = maintainerTargets ? 'https://${additionalApps[1].properties.configuration.ingress.fqdn}' : ''
