Set-StrictMode -Version Latest

function Set-SetupInfraRevision {
    param([System.Collections.IDictionary]$Target, [string]$RepositoryPath)
    $revision = (Get-Content -LiteralPath "$RepositoryPath/Deployment/infra-revision.txt" -Raw).Trim()
    if ($revision -cnotmatch '\A[1-9][0-9]{0,8}\z') { throw 'Invalid infrastructure revision in the setup checkout.' }
    $groupName = $Target['resourceGroupName']
    $group = Invoke-AzureJson @('group', 'show', '--name', $groupName, '--subscription', $Target['subscriptionId'])
    $resourceId = "/subscriptions/$($Target['subscriptionId'])/resourceGroups/$groupName"
    if ($group.id -ne $resourceId -or $group.tags['application'] -ne 'eklee-home-maintenance' -or
        $group.tags['azd-env-name'] -ne $Target['environmentName']) {
        throw 'Cannot stamp infrastructure revision: selected environment does not own this resource group.'
    }
    $null = Invoke-SetupCommand az @('tag', 'update', '--resource-id', $resourceId, '--operation', 'Merge', '--tags', "infraRevision=$revision", '--subscription', $Target['subscriptionId'], '--output', 'none')
    Write-Host "Provisioned infrastructure revision: $revision"
}

function Get-ReminderCadence {
    param([AllowNull()][object]$Value)
    if ($null -eq $Value -or [string]$Value -eq '') { return '1' }
    $cadence = [string]$Value
    if ($cadence -cnotin @('1', '3', '6', '12')) { throw 'Reminder cadence must be 1, 3, 6, or 12 hours.' }
    return $cadence
}

function Read-ReminderCadence {
    param([AllowNull()][object]$Value)
    $default = Get-ReminderCadence $Value
    Write-Host 'Reminder job cadence: 1, 3, 6, or 12 hours (UTC).'
    while ($true) {
        $selection = (Read-Host "Hours [$default]").Trim()
        if (-not $selection) { return $default }
        if ($selection -cin @('1', '3', '6', '12')) { return $selection }
        Write-Warning 'Choose 1, 3, 6, or 12 hours.'
    }
}

function Get-ReminderCron {
    param([AllowNull()][object]$Value)
    $cadence = Get-ReminderCadence $Value
    if ($cadence -eq '1') { return '0 * * * *' }
    return "0 */$cadence * * *"
}

function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments, [switch]$StreamOutput)
    $operation = [System.Collections.Generic.List[string]]::new()
    $operation.Add($Command)
    foreach ($argument in @($Arguments | Select-Object -First 3)) {
        if ($argument -cnotmatch '^[a-z][a-z-]*$') { break }
        $operation.Add($argument)
    }
    $operationName = $operation -join ' '
    if (Get-Variable -Name traceSetupCommands -ValueOnly -ErrorAction Ignore) { Write-Host "Running $operationName..." }
    if ($StreamOutput) { & $Command @Arguments }
    else { $result = & $Command @Arguments }
    if ($LASTEXITCODE -ne 0) { throw "$operationName failed (exit $LASTEXITCODE). Setup stopped. No further setup steps were run." }
    if (-not $StreamOutput) { return $result }
}

function Invoke-AzureJson {
    param([string[]]$Arguments)
    $result = Invoke-SetupCommand az ($Arguments + @('--output', 'json', '--only-show-errors'))
    return ($result -join "`n") | ConvertFrom-Json -AsHashtable
}

function ConvertTo-SetupCustomDomain {
    param([AllowNull()][string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return '' }
    $hostname = $Value.Trim().ToLowerInvariant()
    if ($hostname.EndsWith('.')) { $hostname = $hostname.Substring(0, $hostname.Length - 1) }
    if ($hostname.Length -gt 253 -or $hostname -match '^(?:\d+\.){3}\d+$' -or
        $hostname -notmatch '^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+$') {
        throw 'Custom domain must be a fully qualified DNS hostname.'
    }
    return $hostname
}

function Test-SetupCustomDomainHealth {
    param([string]$Domain)
    try {
        $response = Invoke-WebRequest -Uri "https://$Domain/api/health" -TimeoutSec 5 -MaximumRedirection 0 -ErrorAction Stop
        if ($response.StatusCode -ne 200) { return $false }
        $health = $response.Content | ConvertFrom-Json -AsHashtable -ErrorAction Stop
        return $health['status'] -ceq 'healthy' -and $health['services']['sqlite'] -ceq 'healthy'
    } catch {
        return $false
    }
}

function Get-SetupCustomDomainBindings {
    param([object[]]$Apps, [string[]]$AppNames)
    $bindings = @{}
    foreach ($appName in $AppNames) {
        $matches = @($Apps | Where-Object { $_.name -eq $appName })
        if ($matches.Count -gt 1) { throw "Multiple Container Apps named '$appName' were returned." }
        $domains = @()
        if ($matches.Count -eq 1) {
            foreach ($domain in @($matches[0].properties.configuration.ingress['customDomains'])) {
                if ($null -eq $domain) { continue }
                $binding = @{ name = $domain.name; bindingType = $domain.bindingType }
                if ($domain['certificateId']) { $binding.certificateId = $domain.certificateId }
                $domains += $binding
            }
        }
        $bindings[$appName] = $domains
    }
    return $bindings | ConvertTo-Json -Depth 10 -Compress
}

function Confirm-SetupCustomDomainDns {
    param([string]$Domain, [System.Collections.IDictionary]$App)
    $verificationId = [string]$App.properties['customDomainVerificationId']
    $fqdn = [string]$App.properties.configuration.ingress['fqdn']
    if ([string]::IsNullOrWhiteSpace($verificationId) -or [string]::IsNullOrWhiteSpace($fqdn)) {
        throw 'Azure did not return the DNS verification ID or Container App hostname.'
    }
    Write-Host "Azure could not add '$Domain'. Check the error above and verify these public DNS records:"
    Write-Host "  TXT   asuid.$Domain  $verificationId"
    Write-Host "  CNAME $Domain  $fqdn"
    if ($env:CI -eq 'true' -or [Console]::IsInputRedirected) {
        throw 'Hostname registration failed. Verify DNS and Azure permissions, then rerun setup interactively.'
    }
    $null = Read-Host 'After correcting the issue, press Enter to retry'
}

function Add-SetupCustomDomain {
    param([string]$Domain, [string[]]$Arguments, [System.Collections.IDictionary]$App)
    $addArguments = @('containerapp', 'hostname', 'add') + $Arguments + @('--hostname', $Domain, '--output', 'none')
    try {
        $null = Invoke-SetupCommand az $addArguments
    } catch {
        Confirm-SetupCustomDomainDns -Domain $Domain -App $App
        $null = Invoke-SetupCommand az $addArguments
    }
}

function Assert-SetupTarget {
    param([System.Collections.IDictionary]$Target, [string]$Purpose, [switch]$AllowMissingImage)
    foreach ($property in @('purpose', 'tenantId', 'subscriptionId', 'environmentName', 'location', 'prefix',
            'resourceGroupName', 'appRegistrationName', 'allowedUserObjectId', 'containerImage')) {
        if ($property -eq 'containerImage' -and $AllowMissingImage -and -not $Target[$property]) { continue }
        if ([string]::IsNullOrWhiteSpace([string]$Target[$property])) { throw "Profile requires '$property'." }
    }
    if ($Target.purpose -ne $Purpose) { throw "Use a dedicated $Purpose profile; do not reuse another deployment's resources." }
    foreach ($property in @('tenantId', 'subscriptionId', 'allowedUserObjectId')) {
        $identifier = [guid]::Empty
        if (-not [guid]::TryParse($Target[$property], [ref]$identifier) -or $identifier -eq [guid]::Empty) {
            throw "Profile '$property' must be a non-empty GUID."
        }
    }
    if ($Target.environmentName -notmatch '^[a-z0-9][a-z0-9-]{0,31}$') { throw 'Invalid azd environment name.' }
    if ($Target.prefix -notmatch '^[a-z][a-z0-9]{2,9}$') { throw 'Prefix requires 3-10 lowercase letters/digits, starting with a letter.' }
    if ($Target.resourceGroupName -notmatch '^[a-zA-Z0-9_().-]{1,90}$' -or $Target.resourceGroupName.EndsWith('.')) { throw 'Invalid resource group name.' }
    if ($Target.location -notmatch '^[a-z0-9]+$') { throw 'Use an Azure region name such as eastus.' }
    if ($Target.appRegistrationName -notmatch '^[a-zA-Z0-9_.-]{3,100}$') { throw 'Invalid app registration name.' }
    $null = ConvertTo-SetupCustomDomain $Target['customDomainName']
    if (-not ($AllowMissingImage -and -not $Target['containerImage']) -and $Target.containerImage -notmatch '^ghcr\.io/[a-z0-9._-]+/[a-z0-9._/-]+@sha256:[a-f0-9]{64}$') {
        throw 'Use a public GHCR application image pinned as ghcr.io/owner/package@sha256:<64 lowercase hex digits>.'
    }
}

function Read-SetupProfile {
    param([string]$Path, [string]$Purpose)
    if (-not (Test-Path -LiteralPath $Path)) { throw "Create the $Purpose profile at '$Path'; see docs/deployment.md." }
    $target = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
    if ($target -isnot [System.Collections.IDictionary]) { throw 'Profile must contain exactly one target object.' }
    Assert-SetupTarget -Target $target -Purpose $Purpose
    return $target
}

function Invoke-SetupDeployment {
    param([System.Collections.IDictionary]$Target, [string]$RepositoryPath)
    foreach ($command in @('az', 'azd')) { Get-Command $command -ErrorAction Stop | Out-Null }
    Push-Location $RepositoryPath
    try {
        Connect-ToTarget -Target $Target
        Write-Host "Preparing azd environment '$($Target.environmentName)'..."
        Set-AzdEnvironment -Target $Target -RepositoryPath $RepositoryPath
        Write-Host 'Preparing application registrations...'
        & "$RepositoryPath/Deployment/Before-Provision.ps1"
        Write-Host 'Starting Azure provisioning...'
        Invoke-SetupCommand azd @('up') -StreamOutput
        Set-SetupStorageAccess -Target $Target
        Write-Host "Application URL: $((Get-SetupEnvironment).APP_URL)"
    }
    finally { Pop-Location }
}

function Set-SetupStorageAccess {
    param([System.Collections.IDictionary]$Target)
    $account = Invoke-AzureJson @('account', 'show', '--subscription', $Target.subscriptionId)
    if ($account.tenantId -ne $Target.tenantId -or $account.id -ne $Target.subscriptionId -or $account.user.type -ne 'user') {
        throw 'Storage access requires an Azure CLI user signed in to the selected tenant and subscription.'
    }
    $user = Invoke-AzureJson @('ad', 'signed-in-user', 'show')
    $userId = [guid]::Empty
    if (-not [guid]::TryParse([string]$user.id, [ref]$userId) -or $userId -eq [guid]::Empty) {
        throw 'Could not resolve the signed-in user object ID for storage access.'
    }
    $group = Invoke-AzureJson @('group', 'show', '--name', $Target.resourceGroupName, '--subscription', $Target.subscriptionId)
    if ($group.tags['application'] -ne 'eklee-home-maintenance' -or $group.tags['azd-env-name'] -ne $Target.environmentName) {
        throw 'Selected environment does not own the storage resource group.'
    }
    $storageAccounts = @(Invoke-AzureJson @('storage', 'account', 'list', '--resource-group', $Target.resourceGroupName,
        '--subscription', $Target.subscriptionId))
    if ($storageAccounts.Count -ne 1) { throw 'Expected exactly one application storage account; no storage roles were assigned.' }
    $scope = [string]$storageAccounts[0].id
    $expectedScope = "/subscriptions/$($Target.subscriptionId)/resourceGroups/$($Target.resourceGroupName)/providers/Microsoft.Storage/storageAccounts/"
    if (-not $scope.StartsWith($expectedScope, [StringComparison]::OrdinalIgnoreCase) -or
        $scope.Substring($expectedScope.Length) -notmatch '^[a-z0-9]{3,24}$') {
        throw 'Storage account is outside the selected resource group.'
    }
    foreach ($role in @('Reader', 'Storage File Data Privileged Contributor')) {
        $arguments = @('role', 'assignment', 'list', '--subscription', $Target.subscriptionId,
            '--scope', $scope, '--assignee', $userId.ToString(), '--role', $role)
        $assignments = @(Invoke-AzureJson $arguments)
        if ($assignments.Count -eq 0) {
            try {
                $null = Invoke-AzureJson @('role', 'assignment', 'create', '--subscription', $Target.subscriptionId,
                    '--scope', $scope, '--assignee-object-id', $userId.ToString(), '--assignee-principal-type', 'User', '--role', $role)
            } catch {
                throw "Could not assign '$role' on '$scope'. The setup user needs Microsoft.Authorization/roleAssignments/write (for example, Role Based Access Control Administrator at this scope). Rerun setup after access is granted. $($_.Exception.Message)"
            }
            $assignments = @(Invoke-AzureJson $arguments)
        }
        if ($assignments.Count -eq 0) { throw "Storage role '$role' could not be verified at '$scope'. Allow RBAC propagation and rerun setup." }
    }
    Write-Host "Verified storage RBAC for signed-in user $userId at $scope. Data access may take several minutes to propagate."
}

function Connect-ToTarget {
    param([System.Collections.IDictionary]$Target)
    Write-Host 'Checking Azure CLI sign-in...'
    $currentOutput = & az account show --output json 2>$null
    $account = if ($LASTEXITCODE -eq 0 -and $currentOutput) { ($currentOutput -join "`n") | ConvertFrom-Json -AsHashtable } else { $null }
    $reuseTenant = $null -ne $account -and $account.tenantId -eq $Target.tenantId
    if (-not $reuseTenant) {
        Write-Host 'Signing in to Azure CLI. Complete the Azure sign-in prompt to continue.'
        Invoke-SetupCommand az @('login', '--tenant', $Target.tenantId, '--output', 'none') -StreamOutput
    }
    Write-Host 'Selecting and verifying the Azure CLI subscription...'
    $null = Invoke-SetupCommand az @('account', 'set', '--subscription', $Target.subscriptionId)
    $account = Invoke-AzureJson @('account', 'show')
    if ($account.id -ne $Target.subscriptionId -or $account.tenantId -ne $Target.tenantId) { throw 'Active Azure CLI subscription/tenant does not match the selected target.' }
    Write-Host 'Checking Azure Developer CLI (azd) sign-in...'
    $status = & azd auth login --check-status 2>$null
    $signedIn = $LASTEXITCODE -eq 0
    $accountLine = @($status | Where-Object { $_ -match '^Logged in to Azure as\s+(.+)$' } | Select-Object -First 1)
    $azdAccount = if ($accountLine.Count -eq 1) { ($accountLine[0] -replace '^Logged in to Azure as\s+', '').Trim() } else { '' }
    if ($reuseTenant -and $signedIn -and $account.user.name -and $azdAccount -eq $account.user.name) {
        Write-Host 'Reusing existing Azure CLI and azd authentication.'
    } else {
        Write-Host 'Signing in to azd. Complete the Azure sign-in prompt to continue.'
        Invoke-SetupCommand azd @('auth', 'login', '--tenant-id', $Target.tenantId) -StreamOutput
    }
}

function Set-AzdEnvironment {
    param([System.Collections.IDictionary]$Target, [string]$RepositoryPath)
    Push-Location $RepositoryPath
    try {
        $environments = (Invoke-SetupCommand azd @('env', 'list', '--output', 'json') -join "`n") | ConvertFrom-Json
        if (@($environments | Where-Object Name -eq $Target.environmentName).Count -gt 0) {
            $null = Invoke-SetupCommand azd @('env', 'select', $Target.environmentName)
            $existing = Get-SetupEnvironment
            foreach ($property in @('AZURE_TENANT_ID', 'AZURE_SUBSCRIPTION_ID', 'RESOURCE_GROUP', 'RESOURCE_PREFIX', 'APP_REGISTRATION_NAME', 'SETUP_PURPOSE')) {
                $expected = switch ($property) {
                    'AZURE_TENANT_ID' { $Target.tenantId }
                    'AZURE_SUBSCRIPTION_ID' { $Target.subscriptionId }
                    'RESOURCE_GROUP' { $Target.resourceGroupName }
                    'RESOURCE_PREFIX' { $Target.prefix }
                    'APP_REGISTRATION_NAME' { $Target.appRegistrationName }
                    'SETUP_PURPOSE' { $Target.purpose }
                }
                if ($existing[$property] -and $existing[$property] -ne $expected) { throw "Existing environment '$property' differs; use a new environment instead." }
            }
        }
        else {
            $null = Invoke-SetupCommand azd @('env', 'new', $Target.environmentName, '--subscription', $Target.subscriptionId, '--location', $Target.location)
        }
        $values = @{
            AZURE_TENANT_ID = $Target.tenantId
            AZURE_SUBSCRIPTION_ID = $Target.subscriptionId
            AZURE_LOCATION = $Target.location
            RESOURCE_GROUP = $Target.resourceGroupName
            RESOURCE_PREFIX = $Target.prefix
            APP_REGISTRATION_NAME = $Target.appRegistrationName
            ALLOWED_USER_OBJECT_ID = $Target.allowedUserObjectId
            SETUP_PURPOSE = $Target.purpose
            CUSTOM_DOMAIN_NAME = ConvertTo-SetupCustomDomain $Target['customDomainName']
            CUSTOM_RELEASE_DOMAIN_NAME = ConvertTo-SetupCustomDomain $Target['customReleaseDomainName']
            CUSTOM_BRANCH_DOMAIN_NAME = ConvertTo-SetupCustomDomain $Target['customBranchDomainName']
            REMINDER_CADENCE_HOURS = Get-ReminderCadence $Target['reminderCadenceHours']
        }
        if ($Target['containerImage']) { $values['CONTAINER_IMAGE'] = $Target.containerImage }
        foreach ($entry in $values.GetEnumerator()) { $null = Invoke-SetupCommand azd @('env', 'set', $entry.Key, $entry.Value) }
    }
    finally { Pop-Location }
}

function Stop-SetupRevisions {
    param([string]$ContainerAppName, [string]$ResourceGroupName, [string]$SubscriptionId)
    $arguments = @('--name', $ContainerAppName, '--resource-group', $ResourceGroupName, '--subscription', $SubscriptionId)
    $deadline = (Get-Date).AddMinutes(5)
    while ($true) {
        $app = Invoke-AzureJson (@('containerapp', 'show') + $arguments)
        $provisioningState = [string]$app.properties['provisioningState']
        if ($provisioningState -in @('Succeeded', 'Failed', 'Canceled')) { break }
        $remaining = ($deadline - (Get-Date)).TotalSeconds
        if ($remaining -le 0) {
            throw "Container app '$ContainerAppName' is still provisioning after waiting 5 minutes (state: '$provisioningState'). Rerun setup when it is ready; no revisions were stopped."
        }
        Write-Host "Waiting for '$ContainerAppName' provisioning state '$provisioningState' (up to $([math]::Ceiling($remaining)) seconds remaining)..."
        Start-Sleep -Seconds ([math]::Min(10, $remaining))
    }
    $revisions = @(Invoke-AzureJson (@('containerapp', 'revision', 'list') + $arguments))
    foreach ($revision in $revisions) {
        if ($revision.properties.active) {
            $null = Invoke-SetupCommand az @('containerapp', 'revision', 'deactivate', '--revision', $revision.name,
                '--resource-group', $ResourceGroupName, '--subscription', $SubscriptionId, '--output', 'none')
        }
    }
    while ($true) {
        $replicaCount = 0
        foreach ($revision in $revisions) {
            $replicas = @(Invoke-AzureJson (@('containerapp', 'replica', 'list', '--revision', $revision.name) + $arguments))
            $replicaCount += $replicas.Count
        }
        $app = Invoke-AzureJson (@('containerapp', 'show') + $arguments)
        $provisioningState = [string]$app.properties['provisioningState']
        if ($replicaCount -eq 0 -and $provisioningState -in @('Succeeded', 'Failed', 'Canceled')) { return }
        $remaining = ($deadline - (Get-Date)).TotalSeconds
        if ($remaining -le 0) {
            throw "Container app '$ContainerAppName' is not ready after waiting 5 minutes (replicas: $replicaCount; provisioning state: '$provisioningState'). Rerun setup when it is ready; no new revision was started."
        }
        Write-Host "Waiting for '$ContainerAppName' (old replicas: $replicaCount; provisioning state: '$provisioningState'; up to $([math]::Ceiling($remaining)) seconds remaining)..."
        Start-Sleep -Seconds ([math]::Min(10, $remaining))
    }
}

function Assert-SingleSetupRevision {
    param([string]$ContainerAppName, [string]$ResourceGroupName, [string]$SubscriptionId, [ValidateSet(0, 1)][int]$ExpectedMinimumReplicas = 0)
    $arguments = @('--name', $ContainerAppName, '--resource-group', $ResourceGroupName, '--subscription', $SubscriptionId)
    $app = Invoke-AzureJson (@('containerapp', 'show') + $arguments)
    $revisions = @(Invoke-AzureJson (@('containerapp', 'revision', 'list') + $arguments))
    $active = @($revisions | Where-Object { $_.properties.active })
    if ($active.Count -ne 1 -or $app.properties.template.scale.minReplicas -ne $ExpectedMinimumReplicas -or $app.properties.template.scale.maxReplicas -ne 1) {
        throw "Deployment must have exactly one active revision, minimum replicas set to $ExpectedMinimumReplicas, and maximum replicas set to one."
    }
}

function Get-SetupEnvironment {
    return (Invoke-SetupCommand azd @('env', 'get-values', '--output', 'json') -join "`n") | ConvertFrom-Json -AsHashtable
}

function Get-SetupApplication {
    param([string]$DisplayName)
    $applications = @(Invoke-AzureJson @('ad', 'app', 'list', '--display-name', $DisplayName) | Where-Object { $_.displayName -eq $DisplayName })
    if ($applications.Count -gt 1) { throw "Duplicate app registrations named '$DisplayName'. Resolve them before setup." }
    if ($applications.Count -eq 1) { return $applications[0] }
    return Invoke-AzureJson @('ad', 'app', 'create', '--display-name', $DisplayName, '--sign-in-audience', 'AzureADMyOrg')
}

function Invoke-SetupGraph {
    param([string]$Method, [string]$Uri, [object]$Body)
    $temporaryFile = New-TemporaryFile
    try {
        $Body | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $temporaryFile.FullName -Encoding utf8NoBOM
        $null = Invoke-SetupCommand az @('rest', '--method', $Method, '--url', $Uri, '--body', "@$($temporaryFile.FullName)",
            '--headers', 'Content-Type=application/json', '--output', 'none', '--only-show-errors')
    }
    finally { Remove-Item -LiteralPath $temporaryFile.FullName -Force }
}

function Get-MaintainerOidcSubject {
    param([string]$Repository, [string]$Environment)
    $oidc = (Invoke-SetupCommand gh @('api', "repos/$Repository/actions/oidc/customization/sub",
        '--header', 'X-GitHub-Api-Version: 2026-03-10') -join "`n") | ConvertFrom-Json -AsHashtable
    if ($oidc['use_default'] -ne $true) {
        throw "GitHub repository '$Repository' must use the default OIDC subject template for maintainer setup."
    }
    $legacySubject = "repo:${Repository}:environment:$Environment"
    $subject = $legacySubject
    if ($oidc['sub_claim_prefix']) {
        $prefix = [string]$oidc['sub_claim_prefix']
        $ownerName, $repoName = $Repository.Split('/')
        $ownerPattern = [regex]::Escape($ownerName)
        $repoPattern = [regex]::Escape($repoName)
        if ($prefix -notmatch "\A(?:repo:)?(?:$ownerPattern/$repoPattern|$ownerPattern@[0-9]+/$repoPattern@[0-9]+)\z") {
            throw "GitHub returned an unexpected OIDC subject prefix for '$Repository'."
        }
        if ($prefix -cnotlike 'repo:*') { $prefix = "repo:$prefix" }
        $subject = "${prefix}:environment:$Environment"
    } elseif ($oidc['use_immutable_subject'] -eq $true) {
        throw "GitHub did not return the immutable OIDC subject prefix for '$Repository'. Check its Actions OIDC settings."
    }
    return @{ Current = $subject; Legacy = $legacySubject }
}

function Set-MaintainerIdentity {
    param([System.Collections.IDictionary]$Target, [string]$Repository)
    $subjects = Get-MaintainerOidcSubject -Repository $Repository -Environment dev
    $subject = $subjects.Current
    $legacySubject = $subjects.Legacy
    $null = Invoke-SetupCommand gh @('api', '--method', 'PUT', "repos/$Repository/environments/dev", '--silent')
    $variables = (Invoke-SetupCommand gh @('variable', 'list', '--repo', $Repository, '--env', 'dev', '--json', 'name,value') -join "`n") | ConvertFrom-Json
    $existingClient = @($variables | Where-Object name -eq AZURE_CLIENT_ID)
    $applicationName = "$($Target.appRegistrationName)-github"
    $application = $null
    if ($existingClient.Count -gt 0) {
        $clientId = [guid]::Empty
        if ($existingClient.Count -ne 1 -or -not [guid]::TryParseExact($existingClient[0].value, 'D', [ref]$clientId) -or
            $clientId -eq [guid]::Empty) { throw 'GitHub dev AZURE_CLIENT_ID must be a non-empty GUID.' }
        $applications = @(Invoke-AzureJson @('ad', 'app', 'list', '--filter', "appId eq '$clientId'"))
        if ($applications.Count -gt 1) { throw 'GitHub dev AZURE_CLIENT_ID matched multiple Entra registrations.' }
        if ($applications.Count -eq 1) { $application = $applications[0] }
    }
    if ($null -eq $application) { $application = Get-SetupApplication $applicationName }
    if ($application.displayName -ne $applicationName) { throw 'Existing dev deployment identity belongs to another target.' }
    $principals = @(Invoke-AzureJson @('ad', 'sp', 'list', '--filter', "appId eq '$($application.appId)'"))
    $principal = if ($principals.Count -eq 1) { $principals[0] } else { Invoke-AzureJson @('ad', 'sp', 'create', '--id', $application.appId) }
    $credential = @{
        name = 'github-dev'
        issuer = 'https://token.actions.githubusercontent.com'
        subject = $subject
        audiences = @('api://AzureADTokenExchange')
    }
    $credentials = @(Invoke-AzureJson @('ad', 'app', 'federated-credential', 'list', '--id', $application.id))
    $existing = @($credentials | Where-Object { $_.name -eq 'github-dev' })
    $credentialUri = "https://graph.microsoft.com/v1.0/applications/$($application.id)/federatedIdentityCredentials"
    if ($existing.Count -eq 0) {
        Invoke-SetupGraph POST $credentialUri $credential
    } else {
        $current = $existing[0]
        if ($current.subject -cne $subject -and $current.subject -ne $legacySubject) {
            throw 'Deployment identity is already bound to another repository or OIDC subject.'
        }
        if ($current.issuer -cne $credential.issuer -or @($current.audiences).Count -ne 1 -or
            $current.audiences[0] -cne $credential.audiences[0]) {
            throw 'Existing github-dev credential has an unexpected issuer or audience. Verify it in Microsoft Entra before rerunning setup.'
        }
        if ($current.subject -cne $subject) {
            Invoke-SetupGraph PATCH "$credentialUri/$($current.id)" @{ subject = $subject }
        }
    }
    $scope = "/subscriptions/$($Target.subscriptionId)/resourceGroups/$($Target.resourceGroupName)"
    $assignmentArguments = @('role', 'assignment', 'list', '--subscription', $Target.subscriptionId,
        '--scope', $scope, '--assignee', $principal.id, '--role', 'Contributor')
    $assignments = @(Invoke-AzureJson $assignmentArguments)
    if ($assignments.Count -eq 0) {
        $null = Invoke-AzureJson @('role', 'assignment', 'create', '--subscription', $Target.subscriptionId,
            '--scope', $scope, '--assignee-object-id', $principal.id, '--assignee-principal-type', 'ServicePrincipal', '--role', 'Contributor')
        $assignments = @(Invoke-AzureJson $assignmentArguments)
    }
    if ($assignments.Count -eq 0) {
        throw "GitHub deployment Contributor access could not be verified at '$scope'. Check Azure role-assignment permissions and allow RBAC propagation, then rerun maintainer setup."
    }
    $environment = Get-SetupEnvironment
    $values = @{
        AZURE_CLIENT_ID = $application.appId
        AZURE_TENANT_ID = $Target.tenantId
        AZURE_SUBSCRIPTION_ID = $Target.subscriptionId
        RESOURCE_GROUP = $Target.resourceGroupName
        CONTAINER_APP_NAME = $environment.CONTAINER_APP_NAME
        APP_URL = $environment.APP_URL
        DEV_CONTAINER_APP_NAME = $environment.CONTAINER_APP_NAME
        DEV_APP_URL = $environment.APP_URL
        RELEASE_CONTAINER_APP_NAME = $environment.RELEASE_CONTAINER_APP_NAME
        RELEASE_APP_URL = $environment.RELEASE_APP_URL
        BRANCH_CONTAINER_APP_NAME = $environment.BRANCH_CONTAINER_APP_NAME
        BRANCH_APP_URL = $environment.BRANCH_APP_URL
    }
    foreach ($entry in $values.GetEnumerator()) {
        $null = Invoke-SetupCommand gh @('variable', 'set', $entry.Key, '--body', $entry.Value, '--repo', $Repository, '--env', 'dev')
    }
    Write-Host "GitHub dev deployment identity: $($application.appId)"
    Write-Host "Verified Azure Contributor access: $scope"
    Write-Host 'Configure dev branch restrictions and required reviewers before allowing GitHub deployments.'
}

function Set-RunnerE2eEnvironment {
    param([string]$Repository)
    $uri = "repos/$Repository/environments/runner-e2e"
    $allowed = @('main', 'release/*', 'feature/*', 'fix/*', 'doc/*', 'refactor/*', 'security/*')
    $patterns = $allowed -join ', '
    $existing = Invoke-SetupCommand gh @('api', "repos/$Repository/environments", '--paginate',
        '--jq', '.environments[] | select(.name == "runner-e2e")')
    $environment = if ($existing) { ($existing -join "`n") | ConvertFrom-Json -AsHashtable }
    if (-not $environment -or -not $environment['deployment_branch_policy'] -or
        -not $environment['deployment_branch_policy']['custom_branch_policies']) {
        if ($environment -and @($environment['protection_rules'] | Where-Object { $_ -and $_['type'] -ne 'branch_policy' }).Count) {
            throw "Set runner-e2e to selected branches ($patterns) in GitHub before rerunning setup, so its existing protection rules are preserved."
        }
        $null = Invoke-SetupCommand gh @('api', '--method', 'PUT', $uri, '--silent',
            '--field', 'deployment_branch_policy[protected_branches]=false',
            '--field', 'deployment_branch_policy[custom_branch_policies]=true')
    }
    $policies = @((Invoke-SetupCommand gh @('api', "$uri/deployment-branch-policies", '--paginate',
        '--jq', '.branch_policies[] | [.type, .name] | @tsv')) | Where-Object { $_ })
    $expected = @($allowed | ForEach-Object { "branch`t$_" })
    if (@($policies | Where-Object { $_ -cnotin $expected }).Count) {
        throw "GitHub runner-e2e has unexpected deployment policies. Allow only these branch patterns before rerunning setup: $patterns."
    }
    foreach ($branch in $allowed) {
        if ("branch`t$branch" -cnotin $policies) {
            $null = Invoke-SetupCommand gh @('api', '--method', 'POST', "$uri/deployment-branch-policies", '--silent',
                '--raw-field', "name=$branch", '--raw-field', 'type=branch')
        }
    }
}

function Get-SetupServicePrincipal {
    param([string]$ClientId)
    $principals = @(Invoke-AzureJson @('ad', 'sp', 'list', '--filter', "appId eq '$ClientId'"))
    if ($principals.Count -gt 1) { throw "Multiple Entra service principals found for '$ClientId'." }
    if ($principals.Count -eq 1) { return $principals[0] }
    return Invoke-AzureJson @('ad', 'sp', 'create', '--id', $ClientId)
}

function Set-MaintainerE2eIdentity {
    param([System.Collections.IDictionary]$Target, [string]$Repository)
    $account = Invoke-AzureJson @('account', 'show')
    if ($account.tenantId -ne $Target.tenantId -or $account.user.type -ne 'user') {
        throw 'Sign in with az login as a user in the maintainer profile tenant before configuring runner-e2e.'
    }
    $subjects = Get-MaintainerOidcSubject -Repository $Repository -Environment runner-e2e
    Set-RunnerE2eEnvironment -Repository $Repository

    $graph = 'https://graph.microsoft.com/v1.0'
    $client = Get-SetupApplication "$($Target.appRegistrationName)-e2e-github"
    $api = Get-SetupApplication "$($Target.appRegistrationName)-e2e-api"
    if ($client.signInAudience -ne 'AzureADMyOrg' -or $api.signInAudience -ne 'AzureADMyOrg') {
        throw 'Both runner-e2e registrations must be single-tenant applications.'
    }

    $credential = @{
        name = 'github-runner-e2e'; issuer = 'https://token.actions.githubusercontent.com'
        subject = $subjects.Current; audiences = @('api://AzureADTokenExchange')
    }
    $credentials = @(Invoke-AzureJson @('ad', 'app', 'federated-credential', 'list', '--id', $client.id))
    $credentialUri = "$graph/applications/$($client.id)/federatedIdentityCredentials"
    if ($credentials.Count -eq 0) {
        Invoke-SetupGraph POST $credentialUri $credential
    } else {
        $current = $credentials[0]
        if ($credentials.Count -ne 1 -or $current.name -cne $credential.name -or $current.issuer -cne $credential.issuer -or
            @($current.audiences).Count -ne 1 -or $current.audiences[0] -cne $credential.audiences[0] -or
            ($current.subject -cne $subjects.Current -and $current.subject -cne $subjects.Legacy)) {
            throw 'The runner-e2e client already has an unexpected federated credential. Verify the registration before rerunning setup.'
        }
        if ($current.subject -cne $subjects.Current) {
            Invoke-SetupGraph PATCH "$credentialUri/$($current.id)" @{ subject = $subjects.Current }
        }
    }

    $role = @{ id = '18bb7f08-ee4e-4e51-95c4-f2b4c433ecae'; value = 'E2E.Tester'; isEnabled = $true
        allowedMemberTypes = @('Application'); displayName = 'E2E Tester'; description = 'Run isolated maintenance UI tests.' }
    $roles = @($api['appRoles'] | Where-Object { $_ })
    $identifierUri = "api://$($api.appId)"
    $identifierUris = @($api['identifierUris'] | Where-Object { $_ })
    $apiSettings = $api['api']
    if (($roles.Count -gt 0 -and ($roles.Count -ne 1 -or $roles[0].value -cne $role.value -or
        -not $roles[0].isEnabled -or @($roles[0].allowedMemberTypes).Count -ne 1 -or
        $roles[0].allowedMemberTypes[0] -cne 'Application')) -or
        @($identifierUris | Where-Object { $_ -ne $identifierUri }).Count -gt 0 -or
        ($apiSettings -and @($apiSettings['oauth2PermissionScopes'] | Where-Object { $_ }).Count -gt 0)) {
        throw 'The runner-e2e API registration is not dedicated to the E2E.Tester app role. Verify it before rerunning setup.'
    }
    $apiUpdate = @{}
    if ($roles.Count -eq 0) { $apiUpdate.appRoles = @($role) } else { $role = $roles[0] }
    if ($identifierUris.Count -eq 0) { $apiUpdate.identifierUris = @($identifierUri) }
    if (-not $apiSettings -or $apiSettings['requestedAccessTokenVersion'] -ne 2) {
        $apiUpdate.api = @{ requestedAccessTokenVersion = 2 }
    }
    if ($apiUpdate.Count) { Invoke-SetupGraph PATCH "$graph/applications/$($api.id)" $apiUpdate }

    $clientPrincipal = Get-SetupServicePrincipal $client.appId
    $apiPrincipal = Get-SetupServicePrincipal $api.appId
    if (-not $apiPrincipal['appRoleAssignmentRequired']) {
        Invoke-SetupGraph PATCH "$graph/servicePrincipals/$($apiPrincipal.id)" @{ appRoleAssignmentRequired = $true }
    }
    $assignments = @()
    $next = "$graph/servicePrincipals/$($clientPrincipal.id)/appRoleAssignments"
    while ($next) {
        $page = Invoke-AzureJson @('rest', '--method', 'GET', '--url', $next)
        $assignments += @($page['value'] | Where-Object { $_ })
        $next = $page['@odata.nextLink']
    }
    $otherAssignments = @($assignments | Where-Object { $_.resourceId -ne $apiPrincipal.id -or $_.appRoleId -ne $role.id })
    if ($otherAssignments.Count) { throw 'The runner-e2e client has unexpected Entra app role assignments.' }
    if (-not $assignments.Count) {
        Invoke-SetupGraph POST "$graph/servicePrincipals/$($apiPrincipal.id)/appRoleAssignedTo" @{
            principalId = $clientPrincipal.id; resourceId = $apiPrincipal.id; appRoleId = $role.id
        }
    }

    foreach ($entry in @{
        E2E_TENANT_ID = $Target.tenantId; E2E_CLIENT_ID = $client.appId
        E2E_PRINCIPAL_OBJECT_ID = $clientPrincipal.id; E2E_API_CLIENT_ID = $api.appId
    }.GetEnumerator()) {
        $null = Invoke-SetupCommand gh @('variable', 'set', $entry.Key, '--body', $entry.Value, '--repo', $Repository, '--env', 'runner-e2e')
    }
    Write-Host 'Configured GitHub runner-e2e OIDC and Entra E2E.Tester access without Azure resource permissions.'
}

function Initialize-ReminderVault {
    param([System.Collections.IDictionary]$Target, [ValidateSet('main', 'release', 'branch')][string]$Slot = 'main')
    $vaultScope = "$($Target.subscriptionId)/$($Target.resourceGroupName)"
    if ($Slot -ne 'main') { $vaultScope += "/$Slot" }
    $digest = [System.Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($vaultScope.ToLowerInvariant()))
    $name = 'hmrem' + [Convert]::ToHexString($digest).Substring(0, 18).ToLowerInvariant()
    $tags = @("azd-env-name=$($Target.environmentName)", 'application=eklee-home-maintenance', 'purpose=reminder-key')
    $vaults = @(Invoke-AzureJson @('keyvault', 'list', '--resource-group', $Target.resourceGroupName))
    if (-not @($vaults | Where-Object { $_.name -ceq $name }).Count) {
        $null = Invoke-SetupCommand az (@('keyvault', 'create', '--name', $name, '--resource-group', $Target.resourceGroupName,
            '--location', $Target.location, '--enable-rbac-authorization', 'false', '--enable-purge-protection', 'true',
            '--tags') + $tags + @('--output', 'none'))
    }
    $vault = Invoke-AzureJson @('keyvault', 'show', '--name', $name, '--resource-group', $Target.resourceGroupName)
    if ($vault.tags['azd-env-name'] -cne $Target.environmentName -or $vault.tags['application'] -cne 'eklee-home-maintenance' -or
        $vault.tags['purpose'] -cne 'reminder-key' -or $vault.properties.tenantId -ne $Target.tenantId -or
        $vault.properties.enableRbacAuthorization -ne $false -or $vault.properties.enablePurgeProtection -ne $true) {
        throw 'The existing reminder Key Vault does not match this setup profile.'
    }
    $secrets = @(Invoke-AzureJson @('keyvault', 'secret', 'list', '--vault-name', $name))
    if (-not @($secrets | Where-Object { ([uri]$_.id).AbsolutePath -ceq '/secrets/smtp-encryption-key' }).Count) {
        $access = Invoke-AzureJson @('account', 'get-access-token', '--resource', 'https://vault.azure.net')
        $key = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
        try {
            $result = Invoke-WebRequest -Uri "https://$name.vault.azure.net/secrets/smtp-encryption-key?api-version=7.4" `
                -Method Put -Headers @{ Authorization = "Bearer $($access.accessToken)" } -ContentType 'application/json' `
                -Body (@{ value = $key } | ConvertTo-Json -Compress) -SkipHttpErrorCheck -ErrorAction Stop
            if ($result.StatusCode -ne 200) { throw 'Unexpected Key Vault status.' }
        } catch { throw 'Unable to initialize the encryption key in the reminder Key Vault. Verify the setup identity has secret list and set access.' }
    }
    return $name
}

function Get-ReminderSchedulerRole {
    param([System.Collections.IDictionary]$Api, [switch]$Create)
    $role = @{
        id = '283f2a31-6b75-4a19-9159-a150c42d0bb8'; value = 'Jobs.Invoke'; isEnabled = $true
        allowedMemberTypes = @('Application'); displayName = 'Invoke scheduled jobs'; description = 'Invoke the home maintenance scheduler endpoint.'
    }
    $roles = @($Api['appRoles'] | Where-Object { $_ })
    $matches = @($roles | Where-Object { $_.value -ceq $role.value -or $_.id -eq $role.id })
    if ($matches.Count -eq 0 -and $Create) {
        Invoke-SetupGraph PATCH "https://graph.microsoft.com/v1.0/applications/$($Api.id)" @{ appRoles = @($roles) + @($role) }
    } elseif ($matches.Count -ne 1 -or $matches[0].value -cne $role.value -or $matches[0].id -ne $role.id -or
        -not $matches[0].isEnabled -or @($matches[0].allowedMemberTypes).Count -ne 1 -or $matches[0].allowedMemberTypes[0] -cne 'Application') {
        throw 'The Jobs.Invoke application role is missing or conflicts with the expected role.'
    }
    return $role
}

function Grant-ReminderSchedulerRole {
    param([System.Collections.IDictionary]$Environment)
    $keys = @('REMINDER_SCHEDULER_OBJECT_ID')
    if ($Environment['SETUP_PURPOSE'] -eq 'maintainer') {
        $keys += @('RELEASE_REMINDER_SCHEDULER_OBJECT_ID', 'BRANCH_REMINDER_SCHEDULER_OBJECT_ID')
    }
    $schedulers = @(foreach ($key in $keys) {
        $identifier = [guid]::Empty
        if (-not [guid]::TryParse($Environment[$key], [ref]$identifier) -or $identifier -eq [guid]::Empty) {
            throw "Provisioning did not return a valid scheduler identity for $key."
        }
        $identifier
    })
    if (@($schedulers | Select-Object -Unique).Count -ne $keys.Count) {
        throw 'Each scheduler must have a distinct managed identity.'
    }
    $api = Invoke-AzureJson @('ad', 'app', 'show', '--id', $Environment.API_CLIENT_ID)
    $role = Get-ReminderSchedulerRole -Api $api
    $apiPrincipal = Get-SetupServicePrincipal $api.appId
    $graph = 'https://graph.microsoft.com/v1.0'
    foreach ($scheduler in $schedulers) {
        $assignments = @()
        $next = "$graph/servicePrincipals/$scheduler/appRoleAssignments"
        while ($next) {
            $page = Invoke-AzureJson @('rest', '--method', 'GET', '--url', $next)
            $assignments += @($page['value'] | Where-Object { $_ })
            $next = $page['@odata.nextLink']
        }
        if (@($assignments | Where-Object { $_.resourceId -ne $apiPrincipal.id -or $_.appRoleId -ne $role.id }).Count) {
            throw 'The scheduler managed identity has unexpected Entra app role assignments.'
        }
        if (-not $assignments.Count) {
            Invoke-SetupGraph POST "$graph/servicePrincipals/$($apiPrincipal.id)/appRoleAssignedTo" @{
                principalId = $scheduler.ToString(); resourceId = $apiPrincipal.id; appRoleId = $role.id
            }
        }
    }
}