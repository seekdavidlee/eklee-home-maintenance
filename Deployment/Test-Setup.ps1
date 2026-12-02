#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$mockEnvironment = @{
    SETUP_PURPOSE = 'consumer'
    AZURE_TENANT_ID = '11111111-1111-1111-1111-111111111111'
    AZURE_SUBSCRIPTION_ID = '22222222-2222-2222-2222-222222222222'
    AZURE_ENV_NAME = 'smoke'
    AZURE_LOCATION = 'eastus'
    RESOURCE_PREFIX = 'hmsmoke'
    RESOURCE_GROUP = 'hmsmoke-rg'
    APP_REGISTRATION_NAME = 'hmsmoke'
    ALLOWED_USER_OBJECT_ID = '33333333-3333-3333-3333-333333333333'
    CONTAINER_IMAGE = 'ghcr.io/example/home-maintenance@sha256:' + ('a' * 64)
    SPA_CLIENT_ID = '44444444-4444-4444-4444-444444444444'
    APP_URL = 'https://hmsmoke-app.example.test'
    CONTAINER_APP_NAME = 'hmsmoke-app'
}
$scenario = 'new'
$domainBinding = ''
$global:certificateChecks = 0
$global:bindAttempts = 0
$prompts = [System.Collections.Generic.List[string]]::new()
$calls = [System.Collections.Generic.List[object]]::new()
$persistedScopeIds = [System.Collections.Generic.List[string]]::new()

function azd {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
    $global:LASTEXITCODE = 0
    if (($Arguments[0..1] -join ' ') -eq 'env get-values') { return $mockEnvironment | ConvertTo-Json }
    if (($Arguments[0..1] -join ' ') -eq 'env set') { $mockEnvironment[$Arguments[2]] = $Arguments[3]; return }
    throw "Unexpected mocked azd command: $Arguments"
}

function Read-Host {
    param([string]$Prompt)
    $prompts.Add($Prompt)
    return ''
}

function Start-Sleep { param([int]$Seconds) }

function az {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
    $global:LASTEXITCODE = 0
    if ($scenario -eq 'cli-failure') {
        $global:LASTEXITCODE = 1
        return
    }
    $command = $Arguments[0..1] -join ' '
    $calls.Add(@{ command = $Arguments -join ' ' })
    $result = switch ($command) {
        'account show' { @{ id = $mockEnvironment.AZURE_SUBSCRIPTION_ID; tenantId = $mockEnvironment.AZURE_TENANT_ID } }
        'cloud show' { @{ name = 'AzureCloud' } }
        'group exists' { return $(if ($scenario -eq 'new') { 'false' } else { 'true' }) }
        'group show' { @{ tags = @{
            'azd-env-name' = $(if ($scenario -eq 'wrong-owner') { 'someone-else' } else { 'smoke' })
            'setup-purpose' = 'consumer'; application = 'eklee-home-maintenance'
        } } }
        'ad app' {
            if ($Arguments[2] -eq 'list') {
                $displayName = $Arguments[4]
                @{ displayName = $displayName; signInAudience = 'AzureADMyOrg'
                    id = '55555555-5555-5555-5555-555555555555'
                    appId = $(if ($displayName.EndsWith('-api')) { '66666666-6666-6666-6666-666666666666' } else { $mockEnvironment.SPA_CLIENT_ID })
                    identifierUris = @('api://existing')
                    requiredResourceAccess = @()
                    api = @{ oauth2PermissionScopes = @(); preAuthorizedApplications = @(); requestedAccessTokenVersion = 2 }
                }
            } elseif ($Arguments[2] -eq 'show') {
                @{ id = '55555555-5555-5555-5555-555555555555'; spa = @{ redirectUris = @('http://localhost:5173') } }
            } else { throw 'Unexpected ad app command' }
        }
        'rest --method' {
            $bodyIndex = [array]::IndexOf($Arguments, '--body') + 1
            $body = Get-Content -LiteralPath $Arguments[$bodyIndex].Substring(1) -Raw | ConvertFrom-Json -AsHashtable
            if ($body.ContainsKey('api') -and $body.api.ContainsKey('preAuthorizedApplications')) {
                foreach ($application in $body.api.preAuthorizedApplications) {
                    foreach ($permissionId in $application.delegatedPermissionIds) {
                        if (-not $persistedScopeIds.Contains($permissionId)) { throw 'Preauthorization references a scope that has not been persisted.' }
                    }
                }
            }
            if ($body.ContainsKey('api') -and $body.api.ContainsKey('oauth2PermissionScopes')) {
                foreach ($scope in $body.api.oauth2PermissionScopes) { $persistedScopeIds.Add($scope.id) }
            }
            $calls.Add(@{ graph = $body })
            return
        }
        'containerapp list' { @{ name = 'hmsmoke-app' } }
        'containerapp revision' {
            if ($Arguments[2] -eq 'deactivate') { return }
            if ($Arguments[2] -ne 'list') { throw 'Unexpected revision command' }
            $revisions = @(@{ name = 'hmsmoke-app--old'; properties = @{ active = $true } })
            if ($scenario -eq 'two-active') { $revisions += @{ name = 'hmsmoke-app--other'; properties = @{ active = $true } } }
            return ConvertTo-Json -InputObject $revisions -Depth 10
        }
        'containerapp replica' {
            return $(if ($scenario -eq 'draining') { '[{"name":"old-replica"}]' } else { '[]' })
        }
        'containerapp hostname' {
            if ($Arguments[2] -eq 'bind') {
                $global:bindAttempts++
                if ($scenario -in @('binding-failure', 'certificate-race') -and '--certificate' -notin $Arguments) { $global:LASTEXITCODE = 1 }
            }
            return
        }
        'containerapp env' {
            $global:certificateChecks++
            if ($scenario -eq 'certificate-race' -and $global:certificateChecks -eq 1) { return '[]' }
            if ($scenario -in @('certificate-pending', 'certificate-ready', 'certificate-race')) {
                return ConvertTo-Json -InputObject @(
                    @{ id = '/old-failed-certificate'; type = 'Microsoft.App/managedEnvironments/managedCertificates'; properties = @{ subjectName = 'home.example.com'; provisioningState = 'Failed' } }
                    @{ id = '/managed-certificate'; type = 'Microsoft.App/managedEnvironments/managedCertificates'; properties = @{ subjectName = 'home.example.com'; provisioningState = $(if ($global:certificateChecks -eq 1 -and $scenario -eq 'certificate-pending') { 'Pending' } else { 'Succeeded' }) } }
                ) -Depth 10
            }
            if ($scenario -eq 'certificate-failed') {
                return ConvertTo-Json -InputObject @(@{ id = '/managed-certificate'; type = 'Microsoft.App/managedEnvironments/managedCertificates'; properties = @{ subjectName = 'home.example.com'; provisioningState = 'Failed' } }) -Depth 10
            }
            return '[]'
        }
        'containerapp show' { @{ properties = @{ customDomainVerificationId = 'test-verification-id'; configuration = @{ ingress = @{ fqdn = 'hmsmoke-app.example.test'; customDomains = $(if ($domainBinding) { @(@{ name = 'home.example.com'; bindingType = $domainBinding }) } else { @() }) } }; template = @{ scale = @{ minReplicas = 1; maxReplicas = 1 } } } } }
        default { throw "Unexpected mocked Azure command: $Arguments" }
    }
    return ConvertTo-Json -InputObject $result -Depth 20
}

foreach ($scenario in @('new', 'existing', 'wrong-owner', 'draining')) {
    $calls.Clear()
    $persistedScopeIds.Clear()
    $failure = $null
    try { & "$PSScriptRoot/Before-Provision.ps1" } catch { $failure = $_.Exception.Message }
    if ($scenario -eq 'wrong-owner') {
        if ($failure -notlike '*not owned*') { throw "Wrong-owner scenario did not reject ownership: $failure" }
        if (@($calls | Where-Object { $_.ContainsKey('graph') }).Count -ne 0) { throw 'Ownership failure changed Entra registrations' }
    } elseif ($scenario -eq 'draining') {
        if ($failure -notlike '*still shutting down*') { throw "Draining scenario did not stop: $failure" }
    } else {
        if ($failure) { throw "Scenario $scenario failed: $failure" }
        $patches = @($calls | Where-Object { $_.ContainsKey('graph') })
        $api = $patches[0].graph
        if ($api.api.requestedAccessTokenVersion -ne 2 -or $api.api.oauth2PermissionScopes[0].value -ne 'access_as_user') { throw 'API scope/token contract mismatch' }
        if ($api.identifierUris -notcontains 'api://existing') { throw 'Existing API identifiers removed' }
        if ($patches[1].graph.api.preAuthorizedApplications[0].appId -ne $mockEnvironment.SPA_CLIENT_ID) { throw 'SPA not preauthorized' }
        if ($mockEnvironment.REVISION_SUFFIX -notmatch '^r[a-f0-9]{20}$') { throw 'No unique revision suffix' }
        if ($scenario -eq 'existing' -and @($calls | Where-Object { $_['command'] -like '*revision deactivate*' }).Count -ne 1) { throw 'Old revision not deactivated' }
    }
}
$scenario = 'existing'
$calls.Clear()
& "$PSScriptRoot/After-Provision.ps1"
$redirects = @($calls | Where-Object { $_.ContainsKey('graph') })[0].graph.spa.redirectUris
if ($redirects -notcontains 'http://localhost:5173' -or $redirects -notcontains $mockEnvironment.APP_URL) { throw 'SPA redirect reconciliation lost a redirect' }
$mockEnvironment.CUSTOM_DOMAIN_NAME = 'Home.Example.Com.'
$calls.Clear()
& "$PSScriptRoot/After-Provision.ps1"
$redirects = @($calls | Where-Object { $_.ContainsKey('graph') })[0].graph.spa.redirectUris
if ($redirects -notcontains 'https://home.example.com' -or @($calls | Where-Object { $_['command'] -like '*hostname add*' }).Count -ne 1 -or @($calls | Where-Object { $_['command'] -like '*hostname bind*' }).Count -ne 1) { throw 'Custom domain was not added, bound, and registered.' }
if ($prompts.Count -ne 1 -or $prompts[0] -notlike '*press Enter*') { throw 'DNS confirmation was not requested.' }
$domainBinding = 'SniEnabled'
$calls.Clear()
$prompts.Clear()
& "$PSScriptRoot/After-Provision.ps1"
if ($prompts.Count -ne 0 -or @($calls | Where-Object { $_['command'] -like '*hostname add*' -or $_['command'] -like '*hostname bind*' }).Count -ne 0) { throw 'Existing domain binding was not reused.' }
$domainBinding = ''
$scenario = 'certificate-pending'
$global:certificateChecks = 0
$global:bindAttempts = 0
$calls.Clear()
& "$PSScriptRoot/After-Provision.ps1"
if ($certificateChecks -ne 2 -or $bindAttempts -ne 1 -or @($calls | Where-Object { $_['command'] -like '*hostname bind*--certificate /managed-certificate*' }).Count -ne 1) { throw 'Pending certificate was not reused alongside a failed historical certificate.' }
$scenario = 'certificate-ready'
$global:certificateChecks = 0
$global:bindAttempts = 0
$calls.Clear()
& "$PSScriptRoot/After-Provision.ps1"
if ($certificateChecks -ne 1 -or $bindAttempts -ne 1 -or @($calls | Where-Object { $_['command'] -like '*hostname bind*--certificate /managed-certificate*' }).Count -ne 1) { throw 'Ready certificate was not reused without creating a new request.' }
$scenario = 'certificate-race'
$global:certificateChecks = 0
$global:bindAttempts = 0
$calls.Clear()
& "$PSScriptRoot/After-Provision.ps1"
if ($certificateChecks -ne 2 -or $bindAttempts -ne 2 -or @($calls | Where-Object { $_['command'] -like '*hostname bind*--certificate /managed-certificate*' }).Count -ne 1) { throw 'Certificate created during a failed bind was not recovered.' }
$scenario = 'certificate-failed'
$calls.Clear()
$rejected = $false
try { & "$PSScriptRoot/After-Provision.ps1" } catch { $rejected = $_.Exception.Message -like "*state 'Failed'*" }
if (-not $rejected -or @($calls | Where-Object { $_['command'] -like '*hostname bind*' }).Count -ne 0) { throw 'Failed certificate was not reported before attempting another request.' }
$scenario = 'binding-failure'
$calls.Clear()
$rejected = $false
try { & "$PSScriptRoot/After-Provision.ps1" } catch { $rejected = $true }
if (-not $rejected -or @($calls | Where-Object { $_.ContainsKey('graph') }).Count -ne 0) { throw 'Failed certificate binding did not stop setup.' }
$scenario = 'existing'
$previousCi = $env:CI
try {
    $env:CI = 'true'
    $calls.Clear()
    $rejected = $false
    try { & "$PSScriptRoot/After-Provision.ps1" } catch { $rejected = $_.Exception.Message -like '*interactive terminal*' }
    if (-not $rejected -or @($calls | Where-Object { $_['command'] -like '*hostname add*' }).Count -ne 0) { throw 'Unattended DNS confirmation did not stop before binding.' }
} finally { $env:CI = $previousCi }
foreach ($invalid in @('https://example.com', '192.168.1.1', 'bad..example.com', 'example.com..')) {
    $mockEnvironment.CUSTOM_DOMAIN_NAME = $invalid
    $rejected = $false
    try { & "$PSScriptRoot/After-Provision.ps1" } catch { $rejected = $true }
    if (-not $rejected) { throw "Invalid custom domain accepted: $invalid" }
}
$mockEnvironment.CUSTOM_DOMAIN_NAME = ''
$scenario = 'two-active'
$rejected = $false
try { & "$PSScriptRoot/After-Provision.ps1" } catch { $rejected = $_.Exception.Message -like '*exactly one active revision*' }
if (-not $rejected) { throw 'Multiple active revisions accepted' }
. "$PSScriptRoot/Setup-Common.ps1"
$scenario = 'cli-failure'
$failure = $null
try {
    Invoke-SetupCommand az @('containerapp', 'replica', 'list', '--token', 'private-value')
} catch { $failure = $_.Exception.Message }
if ($failure -notlike 'az containerapp replica list failed (exit 1).*' -or
    $failure -like '*private-value*' -or $failure -like '*--token*') {
    throw "CLI failure did not identify the operation safely: $failure"
}
Write-Output 'Passed: new/existing provisioning, ownership denial, draining-replica denial, Entra scope/redirect preservation, multiple-active-revision denial, and safe CLI failure context (mocked Azure/azd; no cloud calls).'