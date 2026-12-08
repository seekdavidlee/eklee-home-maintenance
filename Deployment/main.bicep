targetScope = 'subscription'

@description('Azure region for the environment.')
param location string

@description('azd environment name, used to guard resource ownership.')
param environmentName string

@description('Consumer or non-production maintainer environment.')
@allowed(['consumer', 'maintainer'])
param setupPurpose string

@description('Dedicated resource group for this environment.')
@minLength(1)
@maxLength(90)
param resourceGroupName string

@description('Short lowercase resource prefix.')
@minLength(3)
@maxLength(10)
param prefix string

@description('Public application image pinned by sha256 digest.')
param containerImage string

@description('Unique revision suffix, set by the preprovision hook even when the image is unchanged.')
param revisionSuffix string

@description('Single Entra tenant.')
param tenantId string

@description('API registration client ID; v2 access-token audience.')
param apiClientId string

@description('SPA registration client ID.')
param spaClientId string

@description('Only this Entra user object ID can access the API.')
param allowedUserObjectId string

@description('Base64-encoded existing custom-domain bindings for each Container App.')
param customDomainBindings string = 'e30='

@description('Optional custom subdomain.')
param customDomainName string = ''

@description('Release custom subdomain for maintainer setup.')
param releaseDomainName string = ''

@description('Branch custom subdomain for maintainer setup.')
param branchDomainName string = ''

@description('Enable email reminder dispatch for a consumer environment.')
param emailReminders string = 'false'

@description('UTC reminder job interval in hours.')
@allowed(['1', '3', '6', '12'])
param reminderCadenceHours string = '1'

@description('Existing Key Vault used to retain the SMTP encryption key.')
param reminderVaultName string = ''

@description('Existing release Key Vault used to retain its SMTP encryption key.')
param releaseReminderVaultName string = ''

@description('Existing branch Key Vault used to retain its SMTP encryption key.')
param branchReminderVaultName string = ''

resource resourceGroup 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: resourceGroupName
  location: location
  tags: {
    'azd-env-name': environmentName
    'setup-purpose': setupPurpose
    application: 'eklee-home-maintenance'
  }
}

module application './resources.bicep' = {
  scope: resourceGroup
  params: {
    location: location
    prefix: prefix
    containerImage: containerImage
    revisionSuffix: revisionSuffix
    tenantId: tenantId
    apiClientId: apiClientId
    spaClientId: spaClientId
    allowedUserObjectId: allowedUserObjectId
    customDomainBindings: json(base64ToString(customDomainBindings))
    customDomainName: customDomainName
    maintainerTargets: setupPurpose == 'maintainer'
    releaseDomainName: releaseDomainName
    branchDomainName: branchDomainName
    emailReminders: setupPurpose == 'maintainer' || emailReminders == 'true'
    reminderCadenceHours: reminderCadenceHours
    reminderVaultName: reminderVaultName
    releaseReminderVaultName: releaseReminderVaultName
    branchReminderVaultName: branchReminderVaultName
  }
}

output RESOURCE_GROUP string = resourceGroup.name
output CONTAINER_APP_NAME string = application.outputs.containerAppName
output APP_URL string = application.outputs.appUrl
output RELEASE_CONTAINER_APP_NAME string = application.outputs.releaseContainerAppName
output RELEASE_APP_URL string = application.outputs.releaseAppUrl
output BRANCH_CONTAINER_APP_NAME string = application.outputs.branchContainerAppName
output BRANCH_APP_URL string = application.outputs.branchAppUrl
output REMINDER_SCHEDULER_OBJECT_ID string = application.outputs.schedulerObjectId
output REMINDER_JOB_NAME string = application.outputs.reminderJobName
output RELEASE_REMINDER_SCHEDULER_OBJECT_ID string = application.outputs.releaseSchedulerObjectId
output BRANCH_REMINDER_SCHEDULER_OBJECT_ID string = application.outputs.branchSchedulerObjectId
output RELEASE_REMINDER_JOB_NAME string = application.outputs.releaseReminderJobName
output BRANCH_REMINDER_JOB_NAME string = application.outputs.branchReminderJobName
