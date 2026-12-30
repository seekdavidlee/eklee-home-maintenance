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
$replacementClientId = '66666666-6666-6666-6666-666666666666'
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
        'ad app list' {
            if ($Arguments[3] -eq '--filter' -and $Arguments[4] -eq "appId eq '$clientId'") {
                if ($script:scenario -eq 'lookup-denied') { throw 'Entra lookup denied' }
                if ($script:scenario -in @('stale-reuse', 'stale-recreate')) { return }
                $name = if ($script:scenario -eq 'wrong-target') { 'other-github' } else { 'hm-test-github' }
                return @{ id = 'application-object'; appId = $clientId; displayName = $name }
            }
            if ($Arguments[3] -eq '--display-name' -and $Arguments[4] -eq 'hm-test-github') {
                if ($script:scenario -eq 'stale-recreate') { return }
                if ($script:scenario -eq 'stale-reuse') {
                    return @{ id = 'application-object'; appId = $replacementClientId; displayName = 'hm-test-github' }
                }
            }
            throw "Unexpected Entra app lookup: $Arguments"
        }
        'ad app create' {
            if ($script:scenario -ne 'stale-recreate' -or $Arguments[4] -ne 'hm-test-github') {
                throw "Unexpected app creation: $Arguments"
            }
            return @{ id = 'application-object'; appId = $replacementClientId; displayName = 'hm-test-github' }
        }
        'ad sp list' { return @{ id = $principalId } }
        'ad app federated-credential' {
            if ($script:scenario -in @('new-credential', 'stale-recreate')) { return }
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
            if ($script:scenario -in @('existing', 'legacy', 'migrate', 'new-credential', 'stale-reuse') -or
                ($script:scenario -in @('create', 'stale-recreate') -and $script:created)) {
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
    return @{ CONTAINER_APP_NAME = 'hm-test-app'; APP_URL = 'https://hm-test.example.com'; RELEASE_CONTAINER_APP_NAME = 'hm-release-app'; RELEASE_APP_URL = 'https://release.example.com'; BRANCH_CONTAINER_APP_NAME = 'hm-branch-app'; BRANCH_APP_URL = 'https://branch.example.com' }
}

function Invoke-SetupGraph {
    param([string]$Method, [string]$Uri, [object]$Body)
    $script:graphCalls.Add(@{ method = $Method; uri = $Uri; body = $Body })
}

foreach ($scenario in @('existing', 'legacy', 'migrate', 'new-credential', 'foreign', 'custom-template', 'create', 'missing', 'denied',
        'stale-reuse', 'stale-recreate', 'lookup-denied', 'wrong-target')) {
    $azureCalls = [System.Collections.Generic.List[object]]::new()
    $githubCalls = [System.Collections.Generic.List[object]]::new()
    $graphCalls = [System.Collections.Generic.List[object]]::new()
    $created = $false
    $failure = $null
    try { $output = @(Set-MaintainerIdentity -Target $target -Repository 'example/home' 6>&1) }
    catch { $failure = $_ }
    $shouldSucceed = $scenario -in @('existing', 'legacy', 'migrate', 'new-credential', 'create', 'stale-reuse', 'stale-recreate')
    if ($shouldSucceed -eq ($null -ne $failure)) { throw "Unexpected result for ${scenario}: $failure" }
    if ($scenario -in @('migrate', 'new-credential', 'stale-recreate')) {
        $method, $suffix = if ($scenario -eq 'migrate') { 'PATCH', '/credential-object' } else { 'POST', '' }
        $uri = "https://graph.microsoft.com/v1.0/applications/application-object/federatedIdentityCredentials$suffix"
        if ($graphCalls.Count -ne 1 -or $graphCalls[0].method -cne $method -or $graphCalls[0].uri -cne $uri -or
            $graphCalls[0].body.subject -cne $immutableSubject) { throw "Unexpected credential write for $scenario." }
        if ($scenario -eq 'migrate' -and $graphCalls[0].body.Count -ne 1) { throw 'Migration must change only the subject.' }
        if ($method -eq 'POST' -and ($graphCalls[0].body.name -cne 'github-dev' -or
            $graphCalls[0].body.issuer -cne 'https://token.actions.githubusercontent.com' -or
            $graphCalls[0].body.audiences[0] -cne 'api://AzureADTokenExchange')) { throw 'Incorrect new credential settings.' }
    } elseif ($graphCalls.Count -ne 0) { throw "Unexpected credential write for $scenario." }
    if ($scenario -eq 'foreign' -and $failure.Exception.Message -notlike '*bound to another repository*') {
        throw 'Missing mismatched subject error.'
    }
    if ($scenario -eq 'custom-template' -and ($failure.Exception.Message -notlike '*default OIDC subject template*' -or
        $githubCalls.Count -ne 1 -or $azureCalls.Count -ne 0)) { throw 'Custom templates must be rejected before writes.' }
    if ($scenario -in @('lookup-denied', 'wrong-target')) {
        $expectedError = if ($scenario -eq 'lookup-denied') { '*Entra lookup denied*' } else { '*belongs to another target*' }
        if ($failure.Exception.Message -notlike $expectedError -or $azureCalls.Count -ne 1) {
            throw "Setup must not replace an unverified or unrelated identity in $scenario."
        }
    }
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
        $expectedRoleCalls = if ($scenario -in @('create', 'stale-recreate')) { 3 } else { 1 }
        if ($roleCalls.Count -ne $expectedRoleCalls) { throw 'Assignment was not reused or verified after creation.' }
        if (($output -join "`n") -notlike "*Verified Azure Contributor access: $scope*") { throw 'Missing access confirmation.' }
        if (@($githubCalls | Where-Object { $_[0] -eq 'variable' -and $_[1] -eq 'set' }).Count -ne 12) {
            throw 'Expected twelve GitHub environment variables.'
        }
        foreach ($expected in @{
            DEV_CONTAINER_APP_NAME = 'hm-test-app'; DEV_APP_URL = 'https://hm-test.example.com'
            RELEASE_CONTAINER_APP_NAME = 'hm-release-app'; RELEASE_APP_URL = 'https://release.example.com'
            BRANCH_CONTAINER_APP_NAME = 'hm-branch-app'; BRANCH_APP_URL = 'https://branch.example.com'
        }.GetEnumerator()) {
            $writes = @($githubCalls | Where-Object { $_[0] -eq 'variable' -and $_[1] -eq 'set' -and $_[2] -eq $expected.Key })
            if ($writes.Count -ne 1 -or $writes[0][4] -ne $expected.Value) { throw "Incorrect target variable: $($expected.Key)." }
        }
        $expectedClientId = if ($scenario -in @('stale-reuse', 'stale-recreate')) { $replacementClientId } else { $clientId }
        $clientWrites = @($githubCalls | Where-Object { $_[0] -eq 'variable' -and $_[1] -eq 'set' -and $_[2] -eq 'AZURE_CLIENT_ID' })
        if ($clientWrites.Count -ne 1 -or $clientWrites[0][4] -ne $expectedClientId) { throw 'Wrong GitHub deployment client ID.' }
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

$e2eClient = @{ id = [guid]::NewGuid().ToString(); appId = [guid]::NewGuid().ToString()
    displayName = 'hm-test-e2e-github'; signInAudience = 'AzureADMyOrg' }
$e2eApi = @{ id = [guid]::NewGuid().ToString(); appId = [guid]::NewGuid().ToString()
    displayName = 'hm-test-e2e-api'; signInAudience = 'AzureADMyOrg' }
$e2eClientPrincipal = [guid]::NewGuid().ToString()
$e2eApiPrincipal = [guid]::NewGuid().ToString()
$e2eRole = @{ id = [guid]::NewGuid().ToString(); value = 'E2E.Tester'; isEnabled = $true; allowedMemberTypes = @('Application') }
$e2eSubject = 'repo:example@123/home@456:environment:runner-e2e'
$e2eBranches = @('main', 'release/*', 'feature/*', 'fix/*', 'doc/*', 'refactor/*', 'security/*')

function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    if ($Command -ne 'gh') { throw "Unexpected command: $Command" }
    $script:githubCalls.Add($Arguments)
    switch ($Arguments[1]) {
        'repos/example/home/actions/oidc/customization/sub' {
            return (@{ use_default = $true; sub_claim_prefix = 'repo:example@123/home@456' } | ConvertTo-Json)
        }
        'repos/example/home/environments' {
            if ($script:scenario -eq 'fresh') { return }
            $custom = $script:scenario -ne 'unrestricted'
            return (@{ deployment_branch_policy = @{ custom_branch_policies = $custom }; protection_rules = @() } | ConvertTo-Json)
        }
        'repos/example/home/environments/runner-e2e/deployment-branch-policies' {
            if ($script:scenario -in @('fresh', 'unrestricted')) { return }
            if ($script:scenario -eq 'unexpected-policy') { return "tag`tmain" }
            if ($script:scenario -eq 'legacy-policy') { return "branch`tmain", "branch`trelease/*" }
            return $e2eBranches | ForEach-Object { "branch`t$_" }
        }
        { $_ -in @('--method', 'set') } { return }
    }
    throw "Unexpected GitHub arguments: $Arguments"
}

function Invoke-AzureJson {
    param([string[]]$Arguments)
    $script:azureCalls.Add($Arguments)
    $fresh = $script:scenario -in @('fresh', 'unrestricted', 'grant-denied')
    switch ($Arguments[0..1] -join ' ') {
        'account show' {
            return @{ tenantId = $(if ($script:scenario -eq 'wrong-tenant') { $e2eApi.appId } else { $target.tenantId }); user = @{ type = 'user' } }
        }
        'ad app' {
            $application = if ($Arguments[4] -eq $e2eClient.displayName) { $e2eClient } else { $e2eApi }
            switch ($Arguments[2]) {
                'list' {
                    if ($fresh) { return }
                    if ($application -eq $e2eApi) {
                        return $e2eApi + @{ appRoles = @($e2eRole); identifierUris = @("api://$($e2eApi.appId)")
                            api = @{ requestedAccessTokenVersion = 2 } }
                    }
                    return $application
                }
                'create' { return $application }
                'federated-credential' {
                    if ($fresh) { return }
                    $subject = if ($script:scenario -eq 'foreign') { 'repo:other/home:environment:runner-e2e' } else { $e2eSubject }
                    return @{ id = 'credential-object'; name = 'github-runner-e2e'; subject = $subject
                        issuer = 'https://token.actions.githubusercontent.com'; audiences = @('api://AzureADTokenExchange') }
                }
            }
        }
        'ad sp' {
            if ($fresh -and $Arguments[2] -eq 'list') { return }
            if ($Arguments[4].Contains($e2eClient.appId)) { return @{ id = $e2eClientPrincipal } }
            return @{ id = $e2eApiPrincipal; appRoleAssignmentRequired = -not $fresh }
        }
        'rest --method' {
            if ($Arguments[2] -cne 'GET' -or $Arguments[4] -notlike "*/$e2eClientPrincipal/appRoleAssignments") {
                throw "Unexpected Graph read: $Arguments"
            }
            if ($fresh) { return @{ value = @() } }
            return @{ value = @(@{ resourceId = $e2eApiPrincipal; appRoleId = $e2eRole.id }) }
        }
    }
    throw "Unexpected Azure arguments: $Arguments"
}

function Invoke-SetupGraph {
    param([string]$Method, [string]$Uri, [object]$Body)
    $script:graphCalls.Add(@{ method = $Method; uri = $Uri; body = $Body })
    if ($script:scenario -eq 'grant-denied' -and $Uri.EndsWith('/appRoleAssignedTo')) { throw 'Entra consent denied' }
}

foreach ($scenario in @('fresh', 'existing', 'legacy-policy', 'unrestricted', 'unexpected-policy', 'foreign', 'wrong-tenant', 'grant-denied')) {
    $azureCalls = [System.Collections.Generic.List[object]]::new()
    $githubCalls = [System.Collections.Generic.List[object]]::new()
    $graphCalls = [System.Collections.Generic.List[object]]::new()
    $failure = $null
    try { $null = Set-MaintainerE2eIdentity -Target $target -Repository 'example/home' 6>&1 }
    catch { $failure = $_ }
    $expectedError = switch ($scenario) {
        'unexpected-policy' { '*unexpected deployment policies*' }
        'foreign' { '*unexpected federated credential*' }
        'wrong-tenant' { '*maintainer profile tenant*' }
        'grant-denied' { '*Entra consent denied*' }
    }
    if (($null -ne $failure) -ne [bool]$expectedError -or ($expectedError -and $failure.Exception.Message -notlike $expectedError)) {
        throw "Unexpected E2E result for ${scenario}: $failure"
    }
    $writes = @($githubCalls | Where-Object { $_[0] -eq 'variable' })
    if ($expectedError) {
        if ($writes.Count) { throw 'E2E setup published variables after a provisioning failure.' }
    } else {
        $values = @{ E2E_TENANT_ID = $target.tenantId; E2E_CLIENT_ID = $e2eClient.appId
            E2E_PRINCIPAL_OBJECT_ID = $e2eClientPrincipal; E2E_API_CLIENT_ID = $e2eApi.appId }
        if ($writes.Count -ne $values.Count) { throw 'Expected four runner-e2e environment variables.' }
        foreach ($write in $writes) {
            if ($write[1] -ne 'set' -or $write[4] -ne $values[$write[2]] -or $write[-1] -ne 'runner-e2e') {
                throw "Unexpected E2E variable write: $write"
            }
        }
    }
    $branchWrites = @($githubCalls | Where-Object { $_[2] -eq 'POST' })
    $expectedBranches = @(switch ($scenario) {
        { $_ -in @('fresh', 'unrestricted') } { $e2eBranches }
        'legacy-policy' { $e2eBranches | Where-Object { $_ -notin @('main', 'release/*') } }
    })
    $actualBranches = @($branchWrites | ForEach-Object {
        if ('type=branch' -cnotin $_) { throw 'E2E setup attempted to add a non-branch policy.' }
        ($_ | Where-Object { $_ -clike 'name=*' }).Substring(5)
    })
    if ((($actualBranches | Sort-Object) -join ',') -cne (($expectedBranches | Sort-Object) -join ',')) {
        throw "Unexpected E2E branch policy writes for ${scenario}: $actualBranches"
    }
    if ($scenario -in @('fresh', 'unrestricted')) {
        if ($graphCalls.Count -ne 4 -or $graphCalls[0].body.subject -ne $e2eSubject -or
            $graphCalls[1].body.api.requestedAccessTokenVersion -ne 2 -or $graphCalls[1].body.appRoles[0].value -ne 'E2E.Tester' -or
            -not $graphCalls[2].body.appRoleAssignmentRequired -or
            $graphCalls[3].uri -notlike "*/$e2eApiPrincipal/appRoleAssignedTo" -or
            $graphCalls[3].body.principalId -ne $e2eClientPrincipal -or
            $graphCalls[3].body.appRoleId -ne $graphCalls[1].body.appRoles[0].id) {
            throw 'Unexpected E2E credential, API, or app role provisioning.'
        }
    } elseif ($scenario -eq 'existing' -and ($graphCalls.Count -or @($githubCalls | Where-Object { $_[1] -eq '--method' }).Count)) {
        throw 'E2E setup tried to recreate existing infrastructure.'
    }
    Write-Host "PASS runner-e2e identity: $scenario"
}

$reminderRole = @{
    id = '283f2a31-6b75-4a19-9159-a150c42d0bb8'; value = 'Jobs.Invoke'; isEnabled = $true
    allowedMemberTypes = @('Application')
}
$reminderApi = @{ appId = [guid]::NewGuid().ToString(); appRoles = @($reminderRole) }
$reminderApiPrincipal = [guid]::NewGuid().ToString()
$schedulerIds = @(1..3 | ForEach-Object { [guid]::NewGuid().ToString() })

function Get-SetupServicePrincipal {
    param([string]$ClientId)
    if ($ClientId -ne $reminderApi.appId) { throw 'Unexpected reminder API registration.' }
    return @{ id = $reminderApiPrincipal }
}

function Invoke-AzureJson {
    param([string[]]$Arguments)
    if (($Arguments -join ' ') -ceq "ad app show --id $($reminderApi.appId)") { return $reminderApi }
    if (($Arguments -join ' ') -cmatch '^rest --method GET --url https://graph\.microsoft\.com/v1\.0/servicePrincipals/([^/]+)/appRoleAssignments$' -and
        $Matches[1] -in $schedulerIds) {
        $readIds.Add($Matches[1])
        if ($scenario -eq 'existing') { return @{ value = @(@{ resourceId = $reminderApiPrincipal; appRoleId = $reminderRole.id }) } }
        return @{ value = @() }
    }
    throw "Unexpected scheduler role lookup: $Arguments"
}

foreach ($scenario in @('consumer', 'maintainer', 'existing', 'duplicate', 'missing')) {
    $graphCalls = [System.Collections.Generic.List[object]]::new()
    $readIds = [System.Collections.Generic.List[string]]::new()
    $configuration = @{
        SETUP_PURPOSE = if ($scenario -eq 'consumer') { 'consumer' } else { 'maintainer' }
        API_CLIENT_ID = $reminderApi.appId
        REMINDER_SCHEDULER_OBJECT_ID = $schedulerIds[0]
        RELEASE_REMINDER_SCHEDULER_OBJECT_ID = $schedulerIds[1]
        BRANCH_REMINDER_SCHEDULER_OBJECT_ID = $schedulerIds[2]
    }
    if ($scenario -eq 'duplicate') { $configuration.BRANCH_REMINDER_SCHEDULER_OBJECT_ID = $schedulerIds[1] }
    if ($scenario -eq 'missing') { $configuration.Remove('BRANCH_REMINDER_SCHEDULER_OBJECT_ID') }
    $failure = $null
    try { Grant-ReminderSchedulerRole -Environment $configuration } catch { $failure = $_ }
    if ($scenario -in @('duplicate', 'missing')) {
        $expected = if ($scenario -eq 'duplicate') { '*distinct managed identity*' } else { '*valid scheduler identity*' }
        if ($failure.Exception.Message -notlike $expected -or $graphCalls.Count -or $readIds.Count) {
            throw "Invalid scheduler configuration was not rejected before calling Graph: $scenario"
        }
    } else {
        $expectedIds = if ($scenario -eq 'consumer') { @($schedulerIds[0]) } else { $schedulerIds }
        if ($failure -or ($readIds -join ',') -cne ($expectedIds -join ',')) { throw "Unexpected scheduler role lookup: $scenario $failure" }
        if ($scenario -eq 'existing') { $expectedIds = @() }
        $assignedIds = @(foreach ($call in $graphCalls) {
            if ($call.method -cne 'POST' -or $call.uri -cne "https://graph.microsoft.com/v1.0/servicePrincipals/$reminderApiPrincipal/appRoleAssignedTo" -or
                $call.body.resourceId -ne $reminderApiPrincipal -or $call.body.appRoleId -ne $reminderRole.id) {
                throw 'Unexpected reminder role assignment.'
            }
            $call.body.principalId
        })
        if (($assignedIds -join ',') -cne ($expectedIds -join ',')) { throw "Unexpected scheduler assignments: $scenario" }
    }
    Write-Host "PASS reminder scheduler identity: $scenario"
}