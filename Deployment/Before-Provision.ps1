#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Setup-Common.ps1"
$traceSetupCommands = $true
$environment = Get-SetupEnvironment
$maintainer = $environment['SETUP_PURPOSE'] -eq 'maintainer'
$remindersEnabled = $maintainer -or $environment['ENABLE_EMAIL_REMINDERS'] -ceq 'true'
$cadence = Get-ReminderCadence $environment['REMINDER_CADENCE_HOURS']
$target = @{
    purpose = $environment.SETUP_PURPOSE
    tenantId = $environment.AZURE_TENANT_ID
    subscriptionId = $environment.AZURE_SUBSCRIPTION_ID
    environmentName = $environment.AZURE_ENV_NAME
    location = $environment.AZURE_LOCATION
    prefix = $environment.RESOURCE_PREFIX
    resourceGroupName = $environment.RESOURCE_GROUP
    appRegistrationName = $environment.APP_REGISTRATION_NAME
    allowedUserObjectId = $environment.ALLOWED_USER_OBJECT_ID
    containerImage = $environment.CONTAINER_IMAGE
    customDomainName = $environment['CUSTOM_DOMAIN_NAME']
}
if ($target.purpose -notin @('consumer', 'maintainer')) { throw 'Run Setup.ps1 or Deployment/Setup-Maintainer.ps1 first.' }
Assert-SetupTarget $target $target.purpose
if ($target.purpose -eq 'maintainer') {
    $domains = @(
        ConvertTo-SetupCustomDomain $environment['CUSTOM_DOMAIN_NAME']
        ConvertTo-SetupCustomDomain $environment['CUSTOM_RELEASE_DOMAIN_NAME']
        ConvertTo-SetupCustomDomain $environment['CUSTOM_BRANCH_DOMAIN_NAME']
    )
    if (@($domains | Where-Object { -not $_ }).Count -gt 0 -or @($domains | Select-Object -Unique).Count -ne 3) {
        throw 'Maintainer setup requires three distinct custom subdomains. Rerun Deployment/Setup-Maintainer.ps1.'
    }
}
$null = Invoke-SetupCommand azd @('env', 'set', 'CUSTOM_DOMAIN_NAME', (ConvertTo-SetupCustomDomain $target.customDomainName))
$account = Invoke-AzureJson @('account', 'show')
if ($account.id -ne $target.subscriptionId -or $account.tenantId -ne $target.tenantId) { throw 'Azure CLI account must match the selected azd environment.' }
if ((Invoke-AzureJson @('cloud', 'show')).name -ne 'AzureCloud') { throw 'The current frontend and API support Azure public cloud only.' }
$exists = Invoke-SetupCommand az @('group', 'exists', '--name', $target.resourceGroupName, '--subscription', $target.subscriptionId)
$groupExists = ($exists -join '').Trim() -eq 'true'
if ($groupExists) {
    $group = Invoke-AzureJson @('group', 'show', '--name', $target.resourceGroupName)
    if ($group.tags['azd-env-name'] -ne $target.environmentName -or $group.tags['setup-purpose'] -ne $target.purpose -or
        $group.tags['application'] -ne 'eklee-home-maintenance') {
        throw 'Resource group is not owned by this setup profile. Use a new, dedicated resource group.'
    }
}
$vaultName = ''
$releaseVaultName = ''
$branchVaultName = ''
if ($remindersEnabled) {
    Write-Host 'Preparing reminder Key Vaults...'
    if (-not $groupExists) {
        $null = Invoke-SetupCommand az @('group', 'create', '--name', $target.resourceGroupName,
            '--location', $target.location, '--subscription', $target.subscriptionId, '--tags',
            "azd-env-name=$($target.environmentName)", "setup-purpose=$($target.purpose)", 'application=eklee-home-maintenance', '--output', 'none')
    }
    $vaultName = Initialize-ReminderVault -Target $target
    if ($maintainer) {
        $releaseVaultName = Initialize-ReminderVault -Target $target -Slot release
        $branchVaultName = Initialize-ReminderVault -Target $target -Slot branch
    }
} elseif ($target.purpose -eq 'consumer' -and $groupExists) {
    $jobName = "$($target.prefix)-reminder-scheduler"
    $jobs = @(Invoke-AzureJson @('containerapp', 'job', 'list', '--resource-group', $target.resourceGroupName))
    if (@($jobs | Where-Object { $_.name -ceq $jobName }).Count -eq 1) {
        $null = Invoke-SetupCommand az @('containerapp', 'job', 'delete', '--name', $jobName,
            '--resource-group', $target.resourceGroupName, '--yes', '--output', 'none')
    }
}
$null = Invoke-SetupCommand azd @('env', 'set', 'ENABLE_EMAIL_REMINDERS', $(if ($remindersEnabled) { 'true' } else { 'false' }))
$null = Invoke-SetupCommand azd @('env', 'set', 'REMINDER_CADENCE_HOURS', $cadence)
$null = Invoke-SetupCommand azd @('env', 'set', 'REMINDER_VAULT_NAME', $vaultName)
$null = Invoke-SetupCommand azd @('env', 'set', 'RELEASE_REMINDER_VAULT_NAME', $releaseVaultName)
$null = Invoke-SetupCommand azd @('env', 'set', 'BRANCH_REMINDER_VAULT_NAME', $branchVaultName)
Write-Host 'Preparing Microsoft Entra application registrations...'
$api = Get-SetupApplication "$($target.appRegistrationName)-api"
$spa = Get-SetupApplication "$($target.appRegistrationName)-spa"
foreach ($application in @($api, $spa)) {
    if ($application.signInAudience -ne 'AzureADMyOrg') { throw 'Use dedicated single-tenant registrations.' }
}
$scopes = @($api.api.oauth2PermissionScopes)
$scope = @($scopes | Where-Object { $_.value -eq 'access_as_user' })
if ($scope.Count -eq 0) {
    $scopes += @{
        id = [guid]::NewGuid().ToString()
        value = 'access_as_user'
        type = 'User'
        isEnabled = $true
        adminConsentDisplayName = 'Access home maintenance'
        adminConsentDescription = 'Access home maintenance on behalf of the signed-in user.'
        userConsentDisplayName = 'Access home maintenance'
        userConsentDescription = 'Access your home maintenance records.'
    }
    $scope = @($scopes | Where-Object { $_.value -eq 'access_as_user' })
}
if ($scope.Count -ne 1 -or -not $scope[0].isEnabled) { throw 'Required delegated scope is disabled or ambiguous.' }
$apiSettings = $api.api
$apiSettings.requestedAccessTokenVersion = 2
$apiSettings.oauth2PermissionScopes = $scopes
Invoke-SetupGraph PATCH "https://graph.microsoft.com/v1.0/applications/$($api.id)" @{
    identifierUris = @(@($api.identifierUris) + "api://$($api.appId)" | Select-Object -Unique)
    api = $apiSettings
}
$authorized = @($apiSettings.preAuthorizedApplications)
$client = @($authorized | Where-Object { $_.appId -eq $spa.appId })
if ($client.Count -eq 0) {
    $authorized += @{ appId = $spa.appId; delegatedPermissionIds = @($scope[0].id) }
} else {
    $client[0].delegatedPermissionIds = @(@($client[0].delegatedPermissionIds) + $scope[0].id | Select-Object -Unique)
}
Invoke-SetupGraph PATCH "https://graph.microsoft.com/v1.0/applications/$($api.id)" @{
    api = @{ preAuthorizedApplications = $authorized }
}
$required = @($spa.requiredResourceAccess | Where-Object { $_.resourceAppId -ne $api.appId })
$required += @{ resourceAppId = $api.appId; resourceAccess = @(@{ id = $scope[0].id; type = 'Scope' }) }
Invoke-SetupGraph PATCH "https://graph.microsoft.com/v1.0/applications/$($spa.id)" @{ requiredResourceAccess = $required }
$null = Invoke-SetupCommand azd @('env', 'set', 'API_CLIENT_ID', $api.appId)
$null = Invoke-SetupCommand azd @('env', 'set', 'SPA_CLIENT_ID', $spa.appId)
$null = Invoke-SetupCommand azd @('env', 'set', 'REVISION_SUFFIX', "r$([guid]::NewGuid().ToString('N').Substring(0, 20))")
$apps = @()
$appNames = @("$($target.prefix)-app")
if ($target.purpose -eq 'maintainer') { $appNames += @("$($target.prefix)-release-app", "$($target.prefix)-branch-app") }
if ($groupExists) {
    $apps = @(Invoke-AzureJson @('containerapp', 'list', '--resource-group', $target.resourceGroupName))
}
$bindings = Get-SetupCustomDomainBindings -Apps $apps -AppNames $appNames
$encodedBindings = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($bindings))
$null = Invoke-SetupCommand azd @('env', 'set', 'CUSTOM_DOMAIN_BINDINGS', $encodedBindings)
if ($groupExists) {
    foreach ($appName in $appNames) {
        $app = @($apps | Where-Object { $_.name -eq $appName })
        if ($app.Count -eq 1) {
            Stop-SetupRevisions -ContainerAppName $app[0].name -ResourceGroupName $target.resourceGroupName -SubscriptionId $target.subscriptionId
        }
    }
}
if ($remindersEnabled) { $null = Get-ReminderSchedulerRole -Api $api -Create }