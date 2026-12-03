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

function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -ne 'gh') { throw "Unexpected command: $Command" }
    $script:githubCalls.Add($Arguments)
    switch ($Arguments[0]) {
        'api' { return }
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
            return @{ name = 'github-dev'; subject = 'repo:example/home:environment:dev' }
        }
        'role assignment list' {
            if ($script:scenario -eq 'existing' -or ($script:scenario -eq 'create' -and $script:created)) {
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

foreach ($scenario in @('existing', 'create', 'missing', 'denied')) {
    $azureCalls = [System.Collections.Generic.List[object]]::new()
    $githubCalls = [System.Collections.Generic.List[object]]::new()
    $created = $false
    $failure = $null
    try { $output = @(Set-MaintainerIdentity -Target $target -Repository 'example/home' 6>&1) }
    catch { $failure = $_ }
    $shouldSucceed = $scenario -in @('existing', 'create')
    if ($shouldSucceed -eq ($null -ne $failure)) { throw "Unexpected result for ${scenario}: $failure" }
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
        $expectedRoleCalls = if ($scenario -eq 'existing') { 1 } else { 3 }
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