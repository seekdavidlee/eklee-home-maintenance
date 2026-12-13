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

@description('Existing custom-domain bindings keyed by Container App name.')
param customDomainBindings object = {}

@description('Optional custom subdomain.')
param customDomainName string = ''

@description('Whether to create additional maintainer targets.')
param maintainerTargets bool = false

@description('Release custom subdomain.')
param releaseDomainName string = ''

@description('Branch custom subdomain.')
param branchDomainName string = ''

@description('Provision the reminder job and enable API endpoints.')
param emailReminders bool = false

@description('UTC reminder job interval in hours.')
@allowed(['1', '3', '6', '12'])
param reminderCadenceHours string = '1'

@description('Existing Key Vault with the persisted SMTP encryption key.')
param reminderVaultName string = ''

@description('Existing release Key Vault with the persisted SMTP encryption key.')
param releaseReminderVaultName string = ''

@description('Existing branch Key Vault with the persisted SMTP encryption key.')
param branchReminderVaultName string = ''

var targets = concat([
  { prefix: prefix, storage: 'sqlite', backups: 'backups', domain: customDomainName, vault: reminderVaultName }
], maintainerTargets ? [
  { prefix: '${prefix}-release', storage: 'sqlite-release', backups: 'backups-release', domain: releaseDomainName, vault: releaseReminderVaultName }
  { prefix: '${prefix}-branch', storage: 'sqlite-branch', backups: 'backups-branch', domain: branchDomainName, vault: branchReminderVaultName }
] : [])

var reminderCron = reminderCadenceHours == '1' ? '0 * * * *' : '0 */${reminderCadenceHours} * * *'

resource reminderVault 'Microsoft.KeyVault/vaults@2024-11-01' existing = [for target in targets: if (emailReminders) {
  name: target.vault
}]

resource reminderApiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = [for target in targets: if (emailReminders) {
  name: '${target.prefix}-reminder-api'
  location: location
}]

resource schedulerIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = [for target in targets: if (emailReminders) {
  name: '${target.prefix}-reminder-scheduler'
  location: location
}]

resource backupIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = [for target in targets: {
  name: '${target.prefix}-backup'
  location: location
}]

resource reminderVaultAccess 'Microsoft.KeyVault/vaults/accessPolicies@2024-11-01' = [for (target, index) in targets: if (emailReminders) {
  parent: reminderVault[index]
  name: 'add'
  properties: {
    accessPolicies: [{
      tenantId: tenantId
      objectId: reminderApiIdentity[index]!.properties.principalId
      permissions: { secrets: ['get'] }
    }]
  }
}]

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

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2025-06-01' = {
  parent: storageAccount
  name: 'default'
}

resource backupContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-06-01' = [for target in targets: {
  parent: blobService
  name: target.backups
  properties: { publicAccess: 'None' }
}]

resource backupAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (target, index) in targets: {
  scope: backupContainer[index]
  name: guid(backupContainer[index].id, backupIdentity[index].id, 'backup-blob-contributor')
  properties: {
    principalId: backupIdentity[index].properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
  }
}]

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2025-06-01' = {
  parent: storageAccount
  name: 'default'
  properties: { shareDeleteRetentionPolicy: { enabled: true, days: 7 } }
}

resource fileShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2025-06-01' = [for target in targets: {
  parent: fileService
  name: target.storage
  properties: { enabledProtocols: 'SMB', shareQuota: 10 }
}]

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

resource environmentStorage 'Microsoft.App/managedEnvironments/storages@2025-07-01' = [for (target, index) in targets: {
  parent: managedEnvironment
  name: target.storage
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccount.listKeys().keys[0].value
      shareName: fileShare[index].name
      accessMode: 'ReadWrite'
    }
  }
}]

resource containerApp 'Microsoft.App/containerApps@2025-07-01' = [for (target, index) in targets: {
  name: '${target.prefix}-app'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: union({ '${backupIdentity[index].id}': {} }, emailReminders ? { '${reminderApiIdentity[index].id}': {} } : {})
  }
  properties: {
    managedEnvironmentId: managedEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Multiple'
      secrets: emailReminders ? [{
        name: 'reminder-encryption-key'
        keyVaultUrl: '${reminderVault[index]!.properties.vaultUri}secrets/smtp-encryption-key'
        identity: reminderApiIdentity[index].id
      }] : []
      ingress: {
        external: true
        targetPort: 8080
        allowInsecure: false
        transport: 'auto'
        customDomains: customDomainBindings[?'${target.prefix}-app'] ?? []
        traffic: [{ latestRevision: true, weight: 100 }]
      }
    }
    template: {
      revisionSuffix: revisionSuffix
      scale: { minReplicas: 0, maxReplicas: 1 }
      containers: [{
        name: 'home-maintenance'
        image: containerImage
        resources: { cpu: json('0.5'), memory: '1Gi' }
        env: concat([
          { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: applicationInsights.properties.ConnectionString }
          { name: 'Logging__ApplicationInsights__LogLevel__Eklee.HomeMaintenance', value: 'Information' }
          { name: 'ConnectionStrings__HomeMaintenance', value: 'Data Source=/data/home-maintenance.db;Foreign Keys=True' }
          { name: 'Backups__ContainerUri', value: '${storageAccount.properties.primaryEndpoints.blob}${backupContainer[index].name}' }
          { name: 'Backups__ManagedIdentityClientId', value: backupIdentity[index].properties.clientId }
          { name: 'Entra__TenantId', value: tenantId }
          { name: 'Entra__Audience', value: apiClientId }
          { name: 'Entra__AllowedUserObjectId', value: allowedUserObjectId }
          { name: 'Entra__RequiredScope', value: 'access_as_user' }
          { name: 'AllowedHosts', value: '${target.prefix}-app.${managedEnvironment.properties.defaultDomain}${empty(target.domain) ? '' : ';${target.domain}'}' }
          { name: 'VITE_AZURE_AD_CLIENT_ID', value: spaClientId }
          { name: 'VITE_AZURE_AD_AUTHORITY', value: '${environment().authentication.loginEndpoint}${tenantId}' }
          { name: 'VITE_AZURE_AD_REDIRECT_URI', value: empty(target.domain) ? 'https://${target.prefix}-app.${managedEnvironment.properties.defaultDomain}' : 'https://${target.domain}' }
          { name: 'VITE_API_SCOPE', value: 'api://${apiClientId}/access_as_user' }
        ], emailReminders ? [
          { name: 'EmailReminders__Enabled', value: 'true' }
          { name: 'EmailReminders__EncryptionKey', secretRef: 'reminder-encryption-key' }
          { name: 'EmailReminders__SchedulerObjectId', value: schedulerIdentity[index]!.properties.principalId }
        ] : [])
        volumeMounts: [{ volumeName: 'sqlite', mountPath: '/data' }]
        probes: [{
          type: 'Readiness'
          httpGet: { path: '/api/health', port: 8080, httpHeaders: [{ name: 'Host', value: '${target.prefix}-app.${managedEnvironment.properties.defaultDomain}' }] }
          initialDelaySeconds: 10
          periodSeconds: 10
        }]
      }]
      volumes: [{ name: 'sqlite', storageName: environmentStorage[index].name, storageType: 'AzureFile', mountOptions: 'nobrl' }]
    }
  }
  dependsOn: [reminderVaultAccess]
}]

resource reminderScheduler 'Microsoft.App/jobs@2025-07-01' = [for (target, index) in targets: if (emailReminders) {
  name: index == 0 ? '${target.prefix}-reminder-scheduler' : '${target.prefix}-scheduler'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${schedulerIdentity[index].id}': {} }
  }
  properties: {
    environmentId: managedEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 300
      replicaRetryLimit: 0
      scheduleTriggerConfig: { cronExpression: reminderCron, parallelism: 1, replicaCompletionCount: 1 }
    }
    template: {
      containers: [{
        name: 'scheduler'
        image: containerImage
        command: ['/bin/sh']
        args: ['/app/invoke-scheduled-jobs.sh']
        resources: { cpu: json('0.25'), memory: '0.5Gi' }
        env: [
          { name: 'SCHEDULER_CLIENT_ID', value: schedulerIdentity[index]!.properties.clientId }
          { name: 'SCHEDULER_API_RESOURCE', value: 'api://${apiClientId}' }
          { name: 'SCHEDULER_API_HOST', value: containerApp[index].properties.configuration.ingress.fqdn }
        ]
      }]
    }
  }
}]

output containerAppName string = containerApp[0].name
output appUrl string = 'https://${containerApp[0].properties.configuration.ingress.fqdn}'
output schedulerObjectId string = emailReminders ? schedulerIdentity[0]!.properties.principalId : ''
output reminderJobName string = emailReminders ? reminderScheduler[0].name : ''
output releaseContainerAppName string = maintainerTargets ? containerApp[1].name : ''
output releaseAppUrl string = maintainerTargets ? 'https://${containerApp[1].properties.configuration.ingress.fqdn}' : ''
output releaseSchedulerObjectId string = maintainerTargets && emailReminders ? schedulerIdentity[1]!.properties.principalId : ''
output releaseReminderJobName string = maintainerTargets && emailReminders ? reminderScheduler[1].name : ''
output branchContainerAppName string = maintainerTargets ? containerApp[2].name : ''
output branchAppUrl string = maintainerTargets ? 'https://${containerApp[2].properties.configuration.ingress.fqdn}' : ''
output branchSchedulerObjectId string = maintainerTargets && emailReminders ? schedulerIdentity[2]!.properties.principalId : ''
output branchReminderJobName string = maintainerTargets && emailReminders ? reminderScheduler[2].name : ''
