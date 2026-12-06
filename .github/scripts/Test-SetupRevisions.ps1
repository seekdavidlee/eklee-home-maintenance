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