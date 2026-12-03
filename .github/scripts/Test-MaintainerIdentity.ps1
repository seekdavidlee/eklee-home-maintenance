#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../Deployment/Setup-Common.ps1"

$target = @{
    subscriptionId = '11111111-1111-1111-1111-111111111111'
    tenantId = '22222222-2222-2222-2222-222222222222'
    resourceGroupName = 'hm-test-rg'
    appRegistrationName = 'hm-test'
}
$scope = "/subscriptions/$($target.subscriptionId)/resourceGroups/$($target.resourceGroupName)"
$clientId = '33333333-3333-3333-3333-333333333333'
$principalId = '44444444-4444-4444-4444-444444444444'
$legacySubject = 'repo:example/home:environment:dev'
$immutableSubject = 'repo:example@123/home@456:environment:dev'

function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -ne 'gh') { throw "Unexpected command: $Command" }
    $script:githubCalls.Add($Arguments)
    switch ($Arguments[0]) {
        'api' {
            if ($Arguments[1] -eq 'repos/example/home/actions/oidc/customization/sub') {
                $settings = @{ use_default = ($script:scenario -ne 'custom-template') }
                if ($script:scenario -ne 'legacy') { $settings.sub_claim_prefix = 'repo:example@123/home@456' }
                return ($settings | ConvertTo-Json)
            }
            if ($Arguments[3] -eq 'repos/example/home/environments/dev') { return }
        }
        'variable' {
            if ($Arguments[1] -eq 'list') {
                return (@(@{ name = 'AZURE_CLIENT_ID'; value = $clientId }) | ConvertTo-Json -AsArray)
            }
            if ($Arguments[1] -eq 'set') { return }
        }
    }
    throw "Unexpected GitHub arguments: $Arguments"
}

function Invoke-AzureJson {
    param([string[]]$Arguments)
    $script:azureCalls.Add($Arguments)
    switch ($Arguments[0..2] -join ' ') {
        'ad app show' { return @{ id = 'application-object'; appId = $clientId; displayName = 'hm-test-github' } }
        'ad sp list' { return @{ id = $principalId } }
        'ad app federated-credential' {
            if ($script:scenario -eq 'new-credential') { return }
            $subject = switch ($script:scenario) {
                { $_ -in @('legacy', 'migrate') } { $legacySubject }
                'foreign' { 'repo:example@123/home@789:environment:dev' }
                default { $immutableSubject }
            }
            return @{
                id = 'credential-object'; name = 'github-dev'; subject = $subject
                issuer = 'https://token.actions.githubusercontent.com'; audiences = @('api://AzureADTokenExchange')
            }
        }
        'role assignment list' {
            if ($script:scenario -in @('existing', 'legacy', 'migrate', 'new-credential') -or
                ($script:scenario -eq 'create' -and $script:created)) {
                return @{ id = 'assignment' }
            }
            return
        }
        'role assignment create' {
            if ($script:scenario -eq 'denied') { throw 'Role assignment denied' }
            $script:created = $true
            return @{ id = 'assignment' }
        }
    }
    throw "Unexpected Azure arguments: $Arguments"
}

function Get-SetupEnvironment {
    return @{ CONTAINER_APP_NAME = 'hm-test-app'; APP_URL = 'https://hm-test.example.com' }
}

function Invoke-SetupGraph {
    param([string]$Method, [string]$Uri, [object]$Body)
    $script:graphCalls.Add(@{ method = $Method; uri = $Uri; body = $Body })
}

foreach ($scenario in @('existing', 'legacy', 'migrate', 'new-credential', 'foreign', 'custom-template', 'create', 'missing', 'denied')) {
    $azureCalls = [System.Collections.Generic.List[object]]::new()
    $githubCalls = [System.Collections.Generic.List[object]]::new()
    $graphCalls = [System.Collections.Generic.List[object]]::new()
    $created = $false
    $failure = $null
    try { $output = @(Set-MaintainerIdentity -Target $target -Repository 'example/home' 6>&1) }
    catch { $failure = $_ }
    $shouldSucceed = $scenario -in @('existing', 'legacy', 'migrate', 'new-credential', 'create')
    if ($shouldSucceed -eq ($null -ne $failure)) { throw "Unexpected result for ${scenario}: $failure" }
    if ($scenario -in @('migrate', 'new-credential')) {
        $method, $suffix = if ($scenario -eq 'migrate') { 'PATCH', '/credential-object' } else { 'POST', '' }
        $uri = "https://graph.microsoft.com/v1.0/applications/application-object/federatedIdentityCredentials$suffix"
        if ($graphCalls.Count -ne 1 -or $graphCalls[0].method -cne $method -or $graphCalls[0].uri -cne $uri -or
            $graphCalls[0].body.subject -cne $immutableSubject) { throw "Unexpected credential write for $scenario." }
        if ($scenario -eq 'migrate' -and $graphCalls[0].body.Count -ne 1) { throw 'Migration must change only the subject.' }
        if ($scenario -eq 'new-credential' -and ($graphCalls[0].body.name -cne 'github-dev' -or
            $graphCalls[0].body.issuer -cne 'https://token.actions.githubusercontent.com' -or
            $graphCalls[0].body.audiences[0] -cne 'api://AzureADTokenExchange')) { throw 'Incorrect new credential settings.' }
    } elseif ($graphCalls.Count -ne 0) { throw "Unexpected credential write for $scenario." }
    if ($scenario -eq 'foreign' -and $failure.Exception.Message -notlike '*bound to another repository*') {
        throw 'Missing mismatched subject error.'
    }
    if ($scenario -eq 'custom-template' -and ($failure.Exception.Message -notlike '*default OIDC subject template*' -or
        $githubCalls.Count -ne 1 -or $azureCalls.Count -ne 0)) { throw 'Custom templates must be rejected before writes.' }
    $roleCalls = @($azureCalls | Where-Object { $_[0] -eq 'role' })
    foreach ($arguments in $roleCalls) {
        if ($arguments[$arguments.IndexOf('--scope') + 1] -ne $scope -or
            $arguments[$arguments.IndexOf('--subscription') + 1] -ne $target.subscriptionId -or
            $arguments[$arguments.IndexOf('--role') + 1] -ne 'Contributor') {
            throw 'Role assignment escaped the intended subscription/resource-group scope.'
        }
        $assigneeFlag = if ($arguments[2] -eq 'create') { '--assignee-object-id' } else { '--assignee' }
        if ($arguments[$arguments.IndexOf($assigneeFlag) + 1] -ne $principalId) { throw 'Wrong deployment principal.' }
    }
    if ($shouldSucceed) {
        $expectedRoleCalls = if ($scenario -eq 'create') { 3 } else { 1 }
        if ($roleCalls.Count -ne $expectedRoleCalls) { throw 'Assignment was not reused or verified after creation.' }
        if (($output -join "`n") -notlike "*Verified Azure Contributor access: $scope*") { throw 'Missing access confirmation.' }
        if (@($githubCalls | Where-Object { $_[0] -eq 'variable' -and $_[1] -eq 'set' }).Count -ne 6) {
            throw 'Expected six GitHub environment variables.'
        }
    } else {
        if (@($githubCalls | Where-Object { $_[0] -eq 'variable' -and $_[1] -eq 'set' }).Count -ne 0) {
            throw 'Setup published environment variables after an RBAC failure.'
        }
        if ($scenario -eq 'missing' -and $failure.Exception.Message -notlike '*could not be verified*') {
            throw 'Missing actionable RBAC verification error.'
        }
    }
    Write-Host "PASS maintainer identity: $scenario"
}

$target['environmentName'] = 'hm-test'
$target['allowedUserObjectId'] = '55555555-5555-5555-5555-555555555555'
$storageScope = "$scope/providers/Microsoft.Storage/storageAccounts/hmteststorage"

function Invoke-AzureJson {
    param([string[]]$Arguments)
    $script:azureCalls.Add($Arguments)
    switch ($Arguments[0..1] -join ' ') {
        'account show' {
            return @{
                id = $target.subscriptionId
                tenantId = $(if ($script:scenario -eq 'wrong-tenant') { $clientId } else { $target.tenantId })
                user = @{ type = $(if ($script:scenario -eq 'service-principal') { 'servicePrincipal' } else { 'user' }) }
            }
        }
        'ad signed-in-user' { return @{ id = $(if ($script:scenario -eq 'invalid-user') { '' } else { $principalId }) } }
        'group show' {
            return @{ tags = @{
                application = 'eklee-home-maintenance'
                'azd-env-name' = $(if ($script:scenario -eq 'wrong-owner') { 'another-env' } else { $target.environmentName })
            } }
        }
        'storage account' {
            if ($script:scenario -eq 'no-storage') { return }
            if ($script:scenario -eq 'ambiguous-storage') { return @(@{ id = $storageScope }, @{ id = "$storageScope-other" }) }
            if ($script:scenario -eq 'wrong-scope') { return @{ id = "$scope/providers/Microsoft.Storage/storageAccounts/other/child" } }
            return @{ id = $storageScope }
        }
        'role assignment' {
            $role = $Arguments[$Arguments.IndexOf('--role') + 1]
            if ($Arguments[2] -eq 'list') {
                if ($script:scenario -eq 'existing' -or ($script:scenario -eq 'create' -and $script:createdRoles.Contains($role))) {
                    return @{ id = 'assignment' }
                }
                return
            }
            if ($Arguments[2] -eq 'create') {
                if ($script:scenario -eq 'denied') { throw 'Role assignment denied' }
                $null = $script:createdRoles.Add($role)
                return @{ id = 'assignment' }
            }
        }
    }
    throw "Unexpected Azure arguments: $Arguments"
}

foreach ($scenario in @('existing', 'create', 'missing', 'denied', 'wrong-tenant', 'service-principal',
        'invalid-user', 'wrong-owner', 'no-storage', 'ambiguous-storage', 'wrong-scope')) {
    $azureCalls = [System.Collections.Generic.List[object]]::new()
    $createdRoles = [System.Collections.Generic.HashSet[string]]::new()
    $failure = $null
    try { $output = @(Set-SetupStorageAccess -Target $target 6>&1) }
    catch { $failure = $_ }
    $shouldSucceed = $scenario -in @('existing', 'create')
    if ($shouldSucceed -eq ($null -ne $failure)) { throw "Unexpected storage result for ${scenario}: $failure" }
    $roleCalls = @($azureCalls | Where-Object { $_[0] -eq 'role' })
    foreach ($arguments in $roleCalls) {
        if ($arguments[$arguments.IndexOf('--scope') + 1] -ne $storageScope -or
            $arguments[$arguments.IndexOf('--subscription') + 1] -ne $target.subscriptionId -or
            $arguments[$arguments.IndexOf('--role') + 1] -notin @('Reader', 'Storage File Data Privileged Contributor')) {
            throw 'Storage assignment escaped the intended account scope or roles.'
        }
        $assigneeFlag = if ($arguments[2] -eq 'create') { '--assignee-object-id' } else { '--assignee' }
        if ($arguments[$arguments.IndexOf($assigneeFlag) + 1] -ne $principalId) { throw 'Storage access was not assigned to the signed-in user.' }
        if ($arguments[2] -eq 'create' -and $arguments[$arguments.IndexOf('--assignee-principal-type') + 1] -ne 'User') {
            throw 'Storage access requires a User principal.'
        }
    }
    if ($shouldSucceed) {
        $expectedRoleCalls = if ($scenario -eq 'existing') { 2 } else { 6 }
        if ($roleCalls.Count -ne $expectedRoleCalls) { throw 'Storage assignments were not reused or verified after creation.' }
        if (($output -join "`n") -notlike '*Verified storage RBAC for signed-in user*') { throw 'Missing storage access confirmation.' }
    } elseif ($scenario -notin @('missing', 'denied') -and $roleCalls.Count -ne 0) {
        throw 'Setup attempted storage RBAC before validating the identity and storage target.'
    }
    if ($scenario -eq 'missing' -and $failure.Exception.Message -notlike '*could not be verified*') { throw 'Missing storage verification error.' }
    if ($scenario -eq 'denied' -and $failure.Exception.Message -notlike '*roleAssignments/write*') { throw 'Missing role-assignment permission guidance.' }
    Write-Host "PASS storage access: $scenario"
}