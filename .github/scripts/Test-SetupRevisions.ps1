#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../Deployment/Setup-Common.ps1"

function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -ne 'az' -or ($Arguments[0..2] -join ' ') -ne 'containerapp revision deactivate') {
        throw "Unexpected command: $Command $Arguments"
    }
    $script:deactivations++
}

function Invoke-AzureJson {
    param([string[]]$Arguments)
    if ($Arguments -notcontains 'test-app' -or $Arguments -notcontains 'test-rg' -or $Arguments -notcontains 'test-sub') {
        throw 'Azure query was not scoped to the target app, resource group, and subscription.'
    }
    if ($Arguments[1] -eq 'revision') {
        if ($script:scenario -eq 'no-revisions') { return }
        return @{ name = 'old-revision'; properties = @{ active = $true } }
    }
    if ($Arguments[1] -eq 'replica') {
        if ($Arguments -notcontains 'old-revision') { throw 'Incorrect revision queried.' }
        if ($script:scenario -eq 'replicas' -and $script:checks -eq 1) { return @{ name = 'old-replica' } }
        return
    }
    if ($Arguments[1] -eq 'show') {
        $script:checks++
        $state = switch ($script:scenario) {
            'provisioning' { if ($script:checks -eq 1) { 'InProgress' } else { 'Succeeded' } }
            'post-provisioning' { if ($script:checks -eq 2) { 'InProgress' } else { 'Succeeded' } }
            'timeout' { 'InProgress' }
            'post-timeout' { if ($script:checks -eq 1) { 'Succeeded' } else { 'InProgress' } }
            'failed' { 'Failed' }
            'canceled' { 'Canceled' }
            default { 'Succeeded' }
        }
        return @{ properties = @{ provisioningState = $state } }
    }
    throw "Unexpected Azure query: $Arguments"
}

function Get-Date { return $script:now }
function Start-Sleep {
    param([double]$Seconds)
    $script:now = $script:now.AddSeconds($Seconds)
    $script:sleeps++
}

foreach ($scenario in @('provisioning', 'post-provisioning', 'replicas', 'no-revisions', 'failed', 'canceled', 'timeout', 'post-timeout')) {
    $script:now = [datetime]'2026-01-01'
    $script:checks = 0
    $script:deactivations = 0
    $script:sleeps = 0
    $failure = $null
    try { Stop-SetupRevisions -ContainerAppName 'test-app' -ResourceGroupName 'test-rg' -SubscriptionId 'test-sub' }
    catch { $failure = $_ }
    if ($scenario -in @('timeout', 'post-timeout')) {
        if ($null -eq $failure -or $failure.Exception.Message -notlike '*test-app*InProgress*') {
            throw 'An unfinished operation must time out with actionable app and state details.'
        }
    } elseif ($null -ne $failure) { throw "Unexpected failure for ${scenario}: $failure" }
    $expectedChecks = if ($scenario -in @('provisioning', 'post-provisioning', 'replicas')) { 3 } elseif ($scenario -eq 'timeout') { 31 } elseif ($scenario -eq 'post-timeout') { 32 } else { 2 }
    if ($script:checks -ne $expectedChecks) { throw "Unexpected number of checks for ${scenario}: $script:checks" }
    $expectedDeactivations = if ($scenario -in @('no-revisions', 'timeout')) { 0 } else { 1 }
    if ($script:deactivations -ne $expectedDeactivations) { throw "Unexpected deactivations for $scenario." }
    $expectedSleeps = if ($scenario -eq 'timeout') { $expectedChecks - 1 } else { $expectedChecks - 2 }
    if ($script:sleeps -ne $expectedSleeps) { throw "Unexpected sleep count for $scenario." }
}
Write-Output 'Container app revision shutdown checks passed.'

function Invoke-AzureJson {
    param([string[]]$Arguments)
    if ($Arguments[1] -eq 'revision') { return @{ name = 'current'; properties = @{ active = $true } } }
    return @{ properties = @{ template = @{ scale = @{ minReplicas = $script:minimum; maxReplicas = $script:maximum } } } }
}
foreach ($case in @(
    @{ minimum = 0; maximum = 1; expected = 0; passes = $true }
    @{ minimum = 1; maximum = 1; expected = 0; passes = $false }
    @{ minimum = 1; maximum = 1; expected = 1; passes = $true }
    @{ minimum = 0; maximum = 2; expected = 0; passes = $false }
)) {
    $script:minimum = $case.minimum
    $script:maximum = $case.maximum
    $passed = $true
    try { Assert-SingleSetupRevision -ContainerAppName 'test-app' -ResourceGroupName 'test-rg' -SubscriptionId 'test-sub' -ExpectedMinimumReplicas $case.expected }
    catch { $passed = $false }
    if ($passed -ne $case.passes) { throw "Unexpected revision validation result for minimum $($case.minimum), maximum $($case.maximum)." }
}
Write-Output 'Container app replica limit checks passed.'

$apps = @(
    @{ name = 'test-app'; properties = @{ configuration = @{ ingress = @{ customDomains = @(
        @{ name = 'home.example.com'; bindingType = 'SniEnabled'; certificateId = '/certificates/test'; extra = 'ignored' }
        @{ name = 'other.example.com'; bindingType = 'Disabled'; certificateId = $null }
    ) } } } }
    @{ name = 'release-app'; properties = @{ configuration = @{ ingress = @{ customDomains = @(
        @{ name = 'release.example.com'; bindingType = 'SniEnabled'; certificateId = '/certificates/release' }
    ) } } } }
    @{ name = 'branch-app'; properties = @{ configuration = @{ ingress = @{ customDomains = $null } } } }
)
$json = Get-SetupCustomDomainBindings -Apps $apps -AppNames @('test-app', 'release-app', 'branch-app', 'new-app')
$encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($json))
$bindings = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded)) | ConvertFrom-Json -AsHashtable
if ($bindings['test-app'].Count -ne 2 -or $bindings['test-app'][0].certificateId -ne '/certificates/test' -or
    $bindings['test-app'][0].ContainsKey('extra') -or $bindings['test-app'][1].ContainsKey('certificateId') -or
    $bindings['release-app'].Count -ne 1 -or $bindings['release-app'][0].certificateId -ne '/certificates/release' -or
    $bindings['branch-app'].Count -ne 0 -or $bindings['new-app'].Count -ne 0) {
    throw 'Existing custom-domain bindings were not captured correctly.'
}
$emptyBindings = Get-SetupCustomDomainBindings -Apps @() -AppNames @('new-app') | ConvertFrom-Json -AsHashtable
if ($emptyBindings['new-app'].Count -ne 0) { throw 'New deployments must start with no custom-domain bindings.' }
$duplicateRejected = $false
try { $null = Get-SetupCustomDomainBindings -Apps @($apps[0], $apps[0]) -AppNames @('test-app') }
catch { $duplicateRejected = $true }
if (-not $duplicateRejected) { throw 'Ambiguous app names must be rejected.' }
Write-Output 'Container app custom-domain binding capture checks passed.'

$app = @{ properties = @{ customDomainVerificationId = 'verification'; configuration = @{ ingress = @{ fqdn = 'test.azurecontainerapps.io' } } } }
$originalCi = $env:CI
try {
    $env:CI = 'true'
    $failure = $null
    try { Confirm-SetupCustomDomainDns -Domain 'home.example.com' -App $app }
    catch { $failure = $_ }
    if ($null -eq $failure -or $failure.Exception.Message -notlike '*Hostname registration failed*') {
        throw 'Noninteractive DNS confirmation must stop with actionable guidance.'
    }
} finally { $env:CI = $originalCi }

$script:addCalls = 0
$script:confirmationCalls = 0
function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -ne 'az' -or ($Arguments[0..2] -join ' ') -ne 'containerapp hostname add' -or
        $Arguments -notcontains 'test-app' -or $Arguments -notcontains 'home.example.com') {
        throw "Unexpected hostname command: $Command $Arguments"
    }
    $script:addCalls++
    if ($script:failFirst -and $script:addCalls -eq 1) { throw 'Azure hostname registration failed.' }
}
function Confirm-SetupCustomDomainDns {
    param([string]$Domain, [System.Collections.IDictionary]$App)
    if ($Domain -ne 'home.example.com') { throw 'Unexpected hostname confirmation.' }
    $script:confirmationCalls++
}
$arguments = @('--name', 'test-app', '--resource-group', 'test-rg', '--subscription', 'test-sub')
$script:failFirst = $false
Add-SetupCustomDomain -Domain 'home.example.com' -Arguments $arguments -App $app
if ($script:addCalls -ne 1 -or $script:confirmationCalls -ne 0) { throw 'Valid DNS must not require confirmation.' }
$script:addCalls = 0
$script:failFirst = $true
Add-SetupCustomDomain -Domain 'home.example.com' -Arguments $arguments -App $app
if ($script:addCalls -ne 2 -or $script:confirmationCalls -ne 1) { throw 'A failed hostname registration must prompt and retry once.' }
Write-Output 'Container app hostname registration checks passed.'

function Invoke-WebRequest {
    param($Uri, $TimeoutSec, $MaximumRedirection)
    if ($Uri -cne 'https://home.example.com/api/health' -or $TimeoutSec -ne 5 -or $MaximumRedirection -ne 0 -or
        $PSBoundParameters.ContainsKey('SkipCertificateCheck')) { throw 'Unexpected health request options.' }
    if ($script:healthScenario -eq 'tls-error') { throw 'TLS validation failed.' }
    $status = if ($script:healthScenario -eq 'redirect') { 302 } else { 200 }
    $content = switch ($script:healthScenario) {
        'invalid' { 'not json' }
        'unhealthy' { '{"status":"unhealthy","services":{"sqlite":"healthy"}}' }
        'missing' { '{"status":"healthy"}' }
        default { '{"status":"healthy","services":{"sqlite":"healthy"}}' }
    }
    return @{ StatusCode = $status; Content = $content }
}
foreach ($healthScenario in @('healthy', 'tls-error', 'redirect', 'invalid', 'unhealthy', 'missing')) {
    $result = Test-SetupCustomDomainHealth -Domain 'home.example.com'
    if ($result -ne ($healthScenario -eq 'healthy')) { throw "Unexpected health result for $healthScenario." }
}
Write-Output 'Custom-domain HTTPS health checks passed.'

function Get-SetupEnvironment {
    return @{
        SETUP_PURPOSE = 'consumer'; ENABLE_EMAIL_REMINDERS = 'false'; APP_URL = 'https://test.azurecontainerapps.io'
        CONTAINER_APP_NAME = 'test-app'; CUSTOM_DOMAIN_NAME = 'home.example.com'; RESOURCE_GROUP = 'test-rg'
        AZURE_SUBSCRIPTION_ID = 'test-sub'; SPA_CLIENT_ID = 'test-spa'
    }
}
function Invoke-AzureJson {
    param([string[]]$Arguments)
    if (($Arguments[0..1] -join ' ') -eq 'containerapp show') {
        $script:appQueries++
        return @{ properties = @{ configuration = @{ ingress = @{ customDomains = @(
            @{ name = 'home.example.com'; bindingType = 'SniEnabled' }
        ) } } } }
    }
    if (($Arguments[0..2] -join ' ') -eq 'ad app show') {
        return @{ id = 'spa-object'; spa = @{ redirectUris = @() } }
    }
    throw "Unexpected Azure query: $Arguments"
}
function Invoke-SetupGraph {
    param($Method, $Uri, $Body)
    if ($Method -ne 'PATCH' -or $Body.spa.redirectUris -notcontains 'https://home.example.com') {
        throw 'SPA redirect registration was skipped or incorrect.'
    }
    $script:graphUpdates++
}
function Assert-SingleSetupRevision {
    param($ContainerAppName, $ResourceGroupName, $SubscriptionId)
    $script:revisionChecks++
}
$hook = Get-Content -Raw "$PSScriptRoot/../../Deployment/After-Provision.ps1"
$hook = $hook.Replace('. "$PSScriptRoot/Setup-Common.ps1"', '')
foreach ($healthScenario in @('healthy', 'tls-error')) {
    $script:appQueries = 0
    $script:graphUpdates = 0
    $script:revisionChecks = 0
    . ([scriptblock]::Create($hook))
    $expectedQueries = if ($healthScenario -eq 'healthy') { 0 } else { 1 }
    if ($script:appQueries -ne $expectedQueries -or $script:graphUpdates -ne 1 -or $script:revisionChecks -ne 1) {
        throw "Post-provision flow did not handle $healthScenario correctly."
    }
}
Write-Output 'Post-provision domain health flow checks passed.'

function Get-SetupEnvironment {
    return @{
        SETUP_PURPOSE = 'consumer'; ENABLE_EMAIL_REMINDERS = 'false'; AZURE_SUBSCRIPTION_ID = 'test-sub'
        AZURE_TENANT_ID = 'test-tenant'; RESOURCE_GROUP = 'test-rg'; RESOURCE_PREFIX = 'test'
        CONTAINER_APP_NAME = 'test-app'
    }
}
function Invoke-AzureJson {
    param([string[]]$Arguments)
    switch (($Arguments | Select-Object -First 2) -join ' ') {
        'account show' { return @{ id = 'test-sub'; tenantId = 'test-tenant' } }
        'containerapp job' {
            if ($script:reminderScenario -eq 'scheduler') { return @{ name = 'test-reminder-scheduler' } }
            return
        }
        'containerapp show' {
            $variables = @()
            if ($script:reminderScenario -in @('true', 'false')) {
                $variables = @(@{ name = 'EmailReminders__Enabled'; value = $script:reminderScenario })
            }
            return @{ properties = @{
                template = @{ containers = @(@{ name = 'home-maintenance'; env = $variables }) }
                configuration = @{ ingress = @{ fqdn = 'test.azurecontainerapps.io' } }
            } }
        }
        default { throw "Unexpected Azure query: $Arguments" }
    }
}
function Invoke-WebRequest {
    param($Uri, $TimeoutSec)
    if ($Uri -cne 'https://test.azurecontainerapps.io/api/health' -or $TimeoutSec -ne 30) {
        throw 'Unexpected reminder deployment health request.'
    }
    return @{ StatusCode = 200 }
}
$smokeCheck = (Get-Content -Raw "$PSScriptRoot/../../Deployment/Test-ReminderDeployment.ps1").Replace(
    '. "$PSScriptRoot/Setup-Common.ps1"', '')
foreach ($reminderScenario in @('absent', 'false', 'true', 'scheduler')) {
    $failure = $null
    try { $null = & ([scriptblock]::Create($smokeCheck)) }
    catch { $failure = $_ }
    if ($reminderScenario -in @('true', 'scheduler')) {
        if ($null -eq $failure -or $failure.Exception.Message -notlike '*Reminders were not disabled*') {
            throw "Disabled reminder check must reject ${reminderScenario}: $failure"
        }
    } elseif ($null -ne $failure) { throw "Disabled reminder check failed for ${reminderScenario}: $failure" }
}
Write-Output 'Disabled reminder deployment checks passed.'

function Get-SetupEnvironment {
    return @{
        SETUP_PURPOSE = 'consumer'; ENABLE_EMAIL_REMINDERS = 'true'; AZURE_SUBSCRIPTION_ID = 'test-sub'
        AZURE_TENANT_ID = 'test-tenant'; RESOURCE_GROUP = 'test-rg'; CONTAINER_APP_NAME = 'test-app'
        REMINDER_JOB_NAME = 'test-scheduler'; REMINDER_SCHEDULER_OBJECT_ID = '11111111-1111-1111-1111-111111111111'
    }
}
function Invoke-AzureJson {
    param([string[]]$Arguments)
    switch (($Arguments | Select-Object -First 2) -join ' ') {
        'account show' { return @{ id = 'test-sub'; tenantId = 'test-tenant' } }
        'containerapp job' {
            $image = if ($script:reminderScenario -eq 'stale-image') { 'old-image' } else { 'current-image' }
            return @{ name = 'test-scheduler'; properties = @{
                configuration = @{ triggerType = 'Schedule'; scheduleTriggerConfig = @{ cronExpression = '0 * * * *' } }
                template = @{ containers = @(@{ name = 'scheduler'; image = $image; env = @(@{
                    name = 'SCHEDULER_API_HOST'; value = 'test.azurecontainerapps.io'
                }) }) }
            } }
        }
        'containerapp show' {
            return @{ properties = @{
                template = @{ containers = @(@{ name = 'home-maintenance'; image = 'current-image'; env = @(
                    @{ name = 'EmailReminders__Enabled'; value = 'true' }
                    @{ name = 'EmailReminders__EncryptionKey'; secretRef = 'reminder-encryption-key' }
                    @{ name = 'EmailReminders__SchedulerObjectId'; value = '11111111-1111-1111-1111-111111111111' }
                ) }) }
                configuration = @{ ingress = @{ fqdn = 'test.azurecontainerapps.io' } }
            } }
        }
        default { throw "Unexpected query: $Arguments" }
    }
}
foreach ($reminderScenario in @('same-image', 'stale-image')) {
    $failure = $null
    try { $null = & ([scriptblock]::Create($smokeCheck)) }
    catch { $failure = $_ }
    if ($reminderScenario -eq 'stale-image') {
        if ($null -eq $failure -or $failure.Exception.Message -notlike '*must use the same image*') { throw 'Stale scheduler images must be rejected.' }
    } elseif ($null -ne $failure) { throw "Matching scheduler image check failed: $failure" }
}
Write-Output 'Scheduler deployment image parity checks passed.'

$setupTokens = $null
$setupErrors = $null
$setupAst = [System.Management.Automation.Language.Parser]::ParseFile(
    "$PSScriptRoot/../../Setup.ps1", [ref]$setupTokens, [ref]$setupErrors)
if ($setupErrors.Count -gt 0) { throw 'Setup.ps1 must parse without errors.' }
$updateFunction = $setupAst.Find({ param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Invoke-VersionOnlyUpdate'
}, $true)
$updateSource = $updateFunction.Extent.Text.Replace('. "$RepositoryPath/Deployment/resolve-container-image.ps1"', '')
. ([scriptblock]::Create($updateSource))
function Get-SetupEnvironment {
    return @{
        AZURE_SUBSCRIPTION_ID = '11111111-1111-1111-1111-111111111111'
        RESOURCE_GROUP = 'test-rg'; CONTAINER_APP_NAME = 'test-app'; REMINDER_JOB_NAME = 'test-scheduler'
    }
}
function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -eq 'azd' -and $Arguments[1] -eq 'list') { return '[{"Name":"test-env"}]' }
    if ($Command -eq 'azd' -and $Arguments[1] -eq 'select') { return }
    if ($Command -eq 'azd' -and $Arguments[1] -eq 'set') { $script:imageSaved = $true; return }
    if ($Command -ne 'az') { throw "Unexpected command: $Command" }
    $script:imageUpdates.Add($Arguments -join ' ')
    if ($script:updateScenario -eq 'job-failure' -and $Arguments[1] -eq 'job') { throw 'Scheduler update failed.' }
}
function Invoke-AzureJson {
    param([string[]]$Arguments)
    switch (($Arguments | Select-Object -First 3) -join ' ') {
        'group show --name' {
            $tags = @{ application = 'eklee-home-maintenance'; 'azd-env-name' = 'test-env' }
            if ($script:updateScenario -ne 'untagged') { $tags['infraRevision'] = '1' }
            return @{ tags = $tags }
        }
        'containerapp show --name' {
            $enabled = if ($script:updateScenario -eq 'disabled') { 'false' } else { 'true' }
            return @{ properties = @{
                configuration = @{ ingress = @{ fqdn = 'test.azurecontainerapps.io' } }
                template = @{ scale = @{ minReplicas = 0; maxReplicas = 1 }; containers = @(@{
                    name = 'home-maintenance'; image = 'ghcr.io/example/home-maintenance:0.3.1'
                    env = @(@{ name = 'EmailReminders__Enabled'; value = $enabled })
                }) }
            } }
        }
        'containerapp job show' {
            if ($Arguments -notcontains 'test-scheduler' -or $Arguments -notcontains 'test-rg' -or
                $Arguments -notcontains '11111111-1111-1111-1111-111111111111') { throw 'Scheduler query must be scoped.' }
            $hostName = if ($script:updateScenario -eq 'wrong-host') { 'other.azurecontainerapps.io' } else { 'test.azurecontainerapps.io' }
            return @{ properties = @{
                configuration = @{ triggerType = 'Schedule' }
                template = @{ containers = @(@{
                    name = 'scheduler'; command = @('/bin/sh'); args = @('/app/invoke-scheduled-jobs.sh')
                    env = @(@{ name = 'SCHEDULER_API_HOST'; value = $hostName })
                }) }
            } }
        }
        default { throw "Unexpected query: $Arguments" }
    }
}
function Resolve-ContainerImage { return "ghcr.io/example/home-maintenance@sha256:$('a' * 64)" }
function Get-ContainerImageLabels {
    param([string]$Image)
    if (-not $Image) { return $null }
    if ($script:updateScenario -eq 'no-metadata') { return @{} }
    $revision = if ($script:updateScenario -eq 'old-infra') { '2' } else { '1' }
    return @{ 'io.eklee.home-maintenance.minimum-infra-revision' = $revision }
}
function Stop-SetupRevisions { $script:shutdownCalled = $true }
function Assert-SingleSetupRevision { }
$blockedUpdates = @('wrong-host', 'untagged', 'old-infra', 'no-metadata')
foreach ($updateScenario in (@('enabled', 'disabled', 'job-failure', 'whatif') + $blockedUpdates)) {
    $script:imageUpdates = [System.Collections.Generic.List[string]]::new()
    $script:shutdownCalled = $false
    $script:imageSaved = $false
    $failure = $null
    try { Invoke-VersionOnlyUpdate -RepositoryPath "$PSScriptRoot/../.." -Confirm:$false -WhatIf:($updateScenario -eq 'whatif') }
    catch { $failure = $_ }
    if (($null -ne $failure) -ne ($updateScenario -in ($blockedUpdates + 'job-failure'))) { throw "Unexpected update result: $updateScenario ($failure)" }
    if ($updateScenario -in @('untagged', 'old-infra') -and $failure.Exception.Message -notlike '*Run Full setup*') { throw $failure }
    $expectedUpdates = if ($updateScenario -in ($blockedUpdates + 'whatif')) { 0 } elseif ($updateScenario -eq 'disabled') { 1 } else { 2 }
    if ($script:imageUpdates.Count -ne $expectedUpdates) { throw "Unexpected image updates: $updateScenario" }
    if ($script:shutdownCalled -ne ($expectedUpdates -gt 0) -or $script:imageSaved -ne ($updateScenario -in @('enabled', 'disabled'))) { throw "Unexpected side effects: $updateScenario" }
    if ($expectedUpdates -eq 2 -and ($script:imageUpdates[1] -notlike 'containerapp job update *--name test-scheduler *--container-name scheduler --image ghcr.io/example/home-maintenance@sha256:*')) {
        throw 'Scheduler must be updated with the selected application image.'
    }
}
Write-Output 'Consumer scheduler image update checks passed.'

& {
    . "$PSScriptRoot/../../Deployment/resolve-container-image.ps1"
    $rootDigest = "sha256:$('a' * 64)"
    $platformDigest = "sha256:$('b' * 64)"
    $configDigest = "sha256:$('c' * 64)"
    function Invoke-RestMethod {
        param([string]$Uri, [hashtable]$Headers)
        switch -Wildcard ($Uri) {
            'https://ghcr.io/token?scope=*' { return [pscustomobject]@{ token = 'test' } }
            "*/manifests/$rootDigest" {
                if ($useIndex) {
                    return [pscustomobject]@{ manifests = @(@{ digest = $platformDigest; platform = @{ os = 'linux'; architecture = 'amd64' } }) }
                }
                return [pscustomobject]@{ config = @{ digest = $configDigest } }
            }
            "*/manifests/$platformDigest" { return [pscustomobject]@{ config = @{ digest = $configDigest } } }
            "*/blobs/$configDigest" { return '{"config":{"Labels":{"io.eklee.home-maintenance.minimum-infra-revision":"1","org.opencontainers.image.version":"0.4.0"}}}' }
            default { throw "Unexpected registry request: $Uri" }
        }
    }
    foreach ($useIndex in @($false, $true)) {
        $labels = Get-ContainerImageLabels -Image "ghcr.io/example/home-maintenance@$rootDigest"
        if ($labels['io.eklee.home-maintenance.minimum-infra-revision'] -cne '1' -or
            $labels['org.opencontainers.image.version'] -cne '0.4.0') { throw 'Could not read the pinned image configuration.' }
    }
}

& {
    $target = @{ resourceGroupName = 'test-rg'; subscriptionId = '11111111-1111-1111-1111-111111111111'; environmentName = 'test-env' }
    $resourceId = "/subscriptions/$($target.subscriptionId)/resourceGroups/test-rg"
    $writes = [System.Collections.Generic.List[string]]::new()
    function Invoke-AzureJson {
        param([string[]]$Arguments)
        if (($Arguments -join ' ') -ne "group show --name test-rg --subscription $($target.subscriptionId)") { throw 'Unscoped resource-group lookup.' }
        return @{ id = $resourceId; tags = @{ application = 'eklee-home-maintenance'; 'azd-env-name' = $owner } }
    }
    function Invoke-SetupCommand {
        param([string]$Command, [string[]]$Arguments)
        $writes.Add("$Command $($Arguments -join ' ')")
    }
    $owner = 'test-env'
    Set-SetupInfraRevision -Target $target -RepositoryPath "$PSScriptRoot/../.."
    if ($writes.Count -ne 1 -or $writes[0] -notlike "az tag update --resource-id $resourceId --operation Merge --tags infraRevision=* --subscription $($target.subscriptionId) --output none") {
        throw 'Expected an infrastructure tag merge on the exact resource group.'
    }
    $owner = 'other-env'
    $rejected = $false
    try { Set-SetupInfraRevision -Target $target -RepositoryPath "$PSScriptRoot/../.." } catch { $rejected = $true }
    if (-not $rejected -or $writes.Count -ne 1) { throw 'Cannot stamp a resource group owned by another environment.' }
}

$cadences = @{
    '1' = '0 * * * *'; '3' = '0 */3 * * *'; '6' = '0 */6 * * *'; '12' = '0 */12 * * *'
}
foreach ($cadence in $cadences.Keys) {
    if ((Get-ReminderCron $cadence) -cne $cadences[$cadence]) { throw "Incorrect cron for $cadence hours." }
}
if ((Get-ReminderCadence $null) -cne '1' -or (Get-ReminderCron '') -cne $cadences['1']) { throw 'Older profiles must default to hourly.' }
foreach ($invalid in @('0', '2', '4', '24', '01', '-1', '1.0')) {
    $rejected = $false
    try { $null = Get-ReminderCadence $invalid } catch { $rejected = $true }
    if (-not $rejected) { throw "Unsupported cadence $invalid was accepted." }
}
$script:answers = [System.Collections.Generic.Queue[string]]::new()
$script:prompts = [System.Collections.Generic.List[string]]::new()
function Read-Host {
    param([string]$Prompt)
    $script:prompts.Add($Prompt)
    if ($script:answers.Count -eq 0) { throw "Unexpected prompt: $Prompt" }
    return $script:answers.Dequeue()
}
$script:answers.Enqueue('2')
$script:answers.Enqueue('6')
if ((Read-ReminderCadence $null) -cne '6' -or $script:prompts.Count -ne 2 -or $script:prompts[0] -cne 'Hours [1]') {
    throw 'Cadence prompt did not reject invalid input or default older profiles to hourly.'
}
$script:prompts.Clear()
$script:answers.Enqueue('')
if ((Read-ReminderCadence '12') -cne '12' -or $script:prompts[0] -cne 'Hours [12]') { throw 'Saved cadence was not the default.' }
Write-Output 'Reminder cadence selection and validation checks passed.'

$script:environmentWrites = @{}
function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -eq 'azd' -and ($Arguments[0..1] -join ' ') -eq 'env list') { return '[]' }
    if ($Command -eq 'azd' -and ($Arguments[0..1] -join ' ') -eq 'env new') { return }
    if ($Command -eq 'azd' -and ($Arguments[0..1] -join ' ') -eq 'env set') { $script:environmentWrites[$Arguments[2]] = $Arguments[3]; return }
    throw "Unexpected azd command: $Command $Arguments"
}
$testTarget = @{
    tenantId = 'tenant'; subscriptionId = 'subscription'; environmentName = 'test'; location = 'eastus'
    prefix = 'test'; resourceGroupName = 'test-rg'; appRegistrationName = 'test-app'
    allowedUserObjectId = 'user'; purpose = 'maintainer'
}
foreach ($cadence in @($null, '1', '3', '6', '12')) {
    $testTarget['reminderCadenceHours'] = $cadence
    Set-AzdEnvironment -Target $testTarget -RepositoryPath "$PSScriptRoot/../.."
    if ($script:environmentWrites['REMINDER_CADENCE_HOURS'] -cne (Get-ReminderCadence $cadence)) { throw 'Cadence did not reach azd.' }
}
Write-Output 'Reminder cadence azd propagation checks passed.'

foreach ($name in @('Get-TargetCatalog', 'Save-TargetCatalog', 'Invoke-ConsumerSetup')) {
    $definition = $setupAst.Find({ param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
    }, $true)
    $source = $definition.Extent.Text.Replace('. "$RepositoryPath/Deployment/resolve-container-image.ps1"', '')
    . ([scriptblock]::Create($source))
}
function Get-Command { param($Name, $ErrorAction) return $Name }
function Read-SetupMode { return $script:setupMode }
function Select-Target { param($Targets) return $Targets[$script:selectedTarget] }
function Complete-ConsumerTarget { param($Target) return $Target }
function Assert-SetupTarget { }
function Resolve-TargetResourceGroupName { param($Target, $RepositoryPath) return $Target }
function Connect-ToTarget { }
function Set-AzdEnvironment { param($Target, $RepositoryPath) $script:deployedCadence = Get-ReminderCadence $Target['reminderCadenceHours'] }
function Confirm-TargetDeployment { return $false }
function Invoke-VersionOnlyUpdate { $script:versionOnlyCalled = $true }
function Resolve-LatestStableContainerImage { return @{ Version = '1.0.0'; Image = 'image' } }
function Invoke-SetupDeployment { param($Target, $RepositoryPath) $script:deployedCadence = $Target['reminderCadenceHours'] }
function Set-MaintainerIdentity { }
function Set-MaintainerE2eIdentity { $script:e2eCalled = $true }
function Set-SetupInfraRevision { }

$script:testDirectory = Join-Path ([IO.Path]::GetTempPath()) "reminder-cadence-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $script:testDirectory | Out-Null
try {
    $consumerPath = Join-Path $script:testDirectory 'consumer.json'
    $consumer = @{
        displayName = 'Home'; purpose = 'consumer'; tenantId = 'tenant'; subscriptionId = 'subscription'
        environmentName = 'home'; prefix = 'home'; resourceGroupName = 'home-rg'
    }
    $otherConsumer = @{
        displayName = 'Other'; purpose = 'consumer'; tenantId = 'tenant'; subscriptionId = 'subscription'
        environmentName = 'other'; prefix = 'other'; resourceGroupName = 'other-rg'; reminderCadenceHours = '12'
    }
    Save-TargetCatalog -Path $consumerPath -Targets @($consumer, $otherConsumer)
    $script:selectedTarget = 0
    $script:setupMode = 'Full'
    $script:prompts.Clear()
    $script:answers.Enqueue('6')
    Invoke-ConsumerSetup -Path $consumerPath -RepositoryPath "$PSScriptRoot/../.." -EnableEmailReminders
    if (@(Get-TargetCatalog $consumerPath)[0]['reminderCadenceHours'] -cne '6' -or $script:deployedCadence -cne '6' -or $script:prompts[0] -cne 'Hours [1]') {
        throw 'Consumer full setup did not persist and propagate cadence from a legacy profile.'
    }
    $script:prompts.Clear()
    $script:answers.Enqueue('')
    Invoke-ConsumerSetup -Path $consumerPath -RepositoryPath "$PSScriptRoot/../.." -EnableEmailReminders
    if ($script:prompts[0] -cne 'Hours [6]' -or @(Get-TargetCatalog $consumerPath)[0]['reminderCadenceHours'] -cne '6') {
        throw 'Consumer full setup did not retain the saved default.'
    }
    $script:prompts.Clear()
    $script:selectedTarget = 1
    $script:answers.Enqueue('3')
    Invoke-ConsumerSetup -Path $consumerPath -RepositoryPath "$PSScriptRoot/../.." -EnableEmailReminders
    $savedConsumers = @(Get-TargetCatalog $consumerPath)
    if ($script:prompts[0] -cne 'Hours [12]' -or $savedConsumers[0]['reminderCadenceHours'] -cne '6' -or
        $savedConsumers[1]['reminderCadenceHours'] -cne '3' -or $script:deployedCadence -cne '3') {
        throw 'Consumer cadence changes must affect only the selected target.'
    }
    $script:selectedTarget = 0
    $script:prompts.Clear()
    Invoke-ConsumerSetup -Path $consumerPath -RepositoryPath "$PSScriptRoot/../.."
    if ($script:prompts.Count -ne 0 -or @(Get-TargetCatalog $consumerPath)[0]['reminderCadenceHours'] -cne '6') {
        throw 'Disabled consumer reminders must not prompt for or change cadence.'
    }
    $script:setupMode = 'VersionOnly'
    $script:versionOnlyCalled = $false
    Invoke-ConsumerSetup -Path $consumerPath -RepositoryPath "$PSScriptRoot/../.."
    if (-not $script:versionOnlyCalled -or $script:prompts.Count -ne 0 -or @(Get-TargetCatalog $consumerPath)[0]['reminderCadenceHours'] -cne '6') {
        throw 'Version-only setup must not prompt for or change cadence.'
    }

    $maintainerPath = Join-Path $script:testDirectory 'maintainer.json'
    @{
        purpose = 'maintainer'; tenantId = 'tenant'; subscriptionId = 'subscription'; environmentName = 'dev'
        location = 'eastus'; prefix = 'dev'; resourceGroupName = 'dev-rg'; appRegistrationName = 'dev-app'
        allowedUserObjectId = 'user'; customDevDomainName = 'dev.example.com'; customDomainName = 'dev.example.com'
        customReleaseDomainName = 'release.example.com'; customBranchDomainName = 'branch.example.com'; containerImage = 'image'
    } | ConvertTo-Json | Set-Content -LiteralPath $maintainerPath
    $maintainerSource = Get-Content -Raw "$PSScriptRoot/../../Deployment/Setup-Maintainer.ps1"
    $maintainerSource = $maintainerSource.Replace('. "$PSScriptRoot/Setup-Common.ps1"', '')
    $maintainerSource = $maintainerSource.Replace('. "$PSScriptRoot/resolve-container-image.ps1"', '')
    $maintainerSource = $maintainerSource.Replace('$repositoryPath = Split-Path -Parent $PSScriptRoot', '$repositoryPath = (Get-Location).Path')
    $maintainerSource = $maintainerSource.Replace('$consumerPath = Join-Path $HOME ''.eklee-home-maintenance/setup.json''', '$consumerPath = Join-Path $script:testDirectory ''missing-consumers.json''')
    $maintainer = [scriptblock]::Create($maintainerSource)
    $script:prompts.Clear()
    $script:answers.Enqueue('12')
    & $maintainer -ProfilePath $maintainerPath -GitHubRepository 'example/test' -Confirm:$false
    $profile = Get-Content -Raw $maintainerPath | ConvertFrom-Json -AsHashtable
    if ($profile['reminderCadenceHours'] -cne '12' -or $script:deployedCadence -cne '12' -or $script:prompts[0] -cne 'Hours [1]') {
        throw 'Maintainer full setup did not persist and propagate cadence from a legacy profile.'
    }
    $script:prompts.Clear()
    $script:answers.Enqueue('3')
    & $maintainer -ProfilePath $maintainerPath -GitHubRepository 'example/test' -Confirm:$false
    $profile = Get-Content -Raw $maintainerPath | ConvertFrom-Json -AsHashtable
    if ($profile['reminderCadenceHours'] -cne '3' -or $script:prompts[0] -cne 'Hours [12]' -or $script:deployedCadence -cne '3') {
        throw 'Maintainer full setup did not offer and update the saved default.'
    }
    $script:prompts.Clear()
    $script:e2eCalled = $false
    & $maintainer -ProfilePath $maintainerPath -GitHubRepository 'example/test' -E2eOnly -Confirm:$false
    $profile = Get-Content -Raw $maintainerPath | ConvertFrom-Json -AsHashtable
    if (-not $script:e2eCalled -or $script:prompts.Count -ne 0 -or $profile['reminderCadenceHours'] -cne '3') {
        throw 'E2E-only setup must not prompt for or change cadence.'
    }
} finally {
    Remove-Item -LiteralPath $script:testDirectory -Recurse -Force
}
Write-Output 'Consumer and maintainer cadence profile flow checks passed.'

function Get-SetupEnvironment {
    $result = @{
        SETUP_PURPOSE = $script:purpose; ENABLE_EMAIL_REMINDERS = 'true'; AZURE_SUBSCRIPTION_ID = 'test-sub'
        AZURE_TENANT_ID = 'test-tenant'; RESOURCE_GROUP = 'test-rg'; REMINDER_CADENCE_HOURS = $script:configuredCadence
    }
    foreach ($slot in @('', 'RELEASE_', 'BRANCH_')) {
        $number = switch ($slot) { '' { 1 } 'RELEASE_' { 2 } 'BRANCH_' { 3 } }
        $result["${slot}CONTAINER_APP_NAME"] = "app$number"
        $result["${slot}REMINDER_JOB_NAME"] = "job$number"
        $result["${slot}REMINDER_SCHEDULER_OBJECT_ID"] = "11111111-1111-1111-1111-11111111111$number"
    }
    return $result
}
function Invoke-AzureJson {
    param([string[]]$Arguments)
    switch (($Arguments | Select-Object -First 2) -join ' ') {
        'account show' { return @{ id = 'test-sub'; tenantId = 'test-tenant' } }
        'containerapp job' {
            foreach ($number in 1..3) {
                $cron = if ($script:wrongCron -and $number -eq 3) { 'invalid' } else { Get-ReminderCron $script:configuredCadence }
                @{ name = "job$number"; properties = @{
                    configuration = @{ triggerType = 'Schedule'; scheduleTriggerConfig = @{ cronExpression = $cron } }
                    template = @{ containers = @(@{ name = 'scheduler'; image = 'current-image'; env = @(@{
                        name = 'SCHEDULER_API_HOST'; value = 'test.azurecontainerapps.io'
                    }) }) }
                } }
            }
        }
        'containerapp show' {
            $number = ($Arguments[[array]::IndexOf($Arguments, '--name') + 1] -replace '^app', '')
            return @{ properties = @{
                template = @{ containers = @(@{ name = 'home-maintenance'; image = 'current-image'; env = @(
                    @{ name = 'EmailReminders__Enabled'; value = 'true' }
                    @{ name = 'EmailReminders__EncryptionKey'; secretRef = 'reminder-encryption-key' }
                    @{ name = 'EmailReminders__SchedulerObjectId'; value = "11111111-1111-1111-1111-11111111111$number" }
                ) }) }
                configuration = @{ ingress = @{ fqdn = 'test.azurecontainerapps.io' } }
            } }
        }
        default { throw "Unexpected query: $Arguments" }
    }
}
foreach ($purpose in @('consumer', 'maintainer')) {
    foreach ($configuredCadence in @($null, '1', '3', '6', '12')) {
        $script:wrongCron = $false
        $result = @(& ([scriptblock]::Create($smokeCheck)))
        $expectedCount = if ($purpose -eq 'consumer') { 1 } else { 3 }
        if ($result.Count -ne $expectedCount) { throw 'Deployment verification did not check every expected job.' }
    }
}
$script:purpose = 'maintainer'
$script:configuredCadence = '6'
$script:wrongCron = $true
$rejected = $false
try { $null = & ([scriptblock]::Create($smokeCheck)) } catch { $rejected = $_.Exception.Message -like '*scheduler cadence*' }
if (-not $rejected) { throw 'Deployment verification must reject a mismatched branch scheduler.' }
Write-Output 'Consumer and maintainer scheduler cadence verification checks passed.'