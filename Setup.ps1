#Requires -Version 7.4
<#
.SYNOPSIS
    Selects full Azure setup or an image-only update using the reference setup process.
.DESCRIPTION
    Full setup collects and saves consumer targets, selects a target, prepares its
    azd environment, selects a published image, confirms deployment, and runs azd up.
    Version-only setup selects an existing azd environment and updates its image
    without provisioning infrastructure or changing Entra registrations.
.PARAMETER ProfilePath
    Consumer target catalog stored under the current user's home directory.
.PARAMETER EnableEmailReminders
    Provision scheduled reminder dispatch without requesting SMTP credentials.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateNotNullOrEmpty()]
    [string]$ProfilePath = (Join-Path $HOME '.eklee-home-maintenance/setup.json'),
    [switch]$EnableEmailReminders
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Deployment/Setup-Common.ps1"

function Read-SetupMode {
    Write-Host 'Choose a setup operation:'
    Write-Host '1. Full setup (configure a target and run azd up)'
    Write-Host '2. Version-only update (change an existing Container App image)'
    Write-Host 'Q. Quit'
    while ($true) {
        switch ((Read-Host 'Selection').Trim().ToUpperInvariant()) {
            '1' { return 'Full' }
            '2' { return 'VersionOnly' }
            'Q' { return 'Quit' }
            default { Write-Warning 'Choose 1, 2, or Q.' }
        }
    }
}

function Read-RequiredValue {
    param([string]$Prompt, [string]$DefaultValue)
    while ($true) {
        $label = if ($DefaultValue) { "$Prompt [$DefaultValue]" } else { $Prompt }
        $value = (Read-Host $label).Trim()
        if (-not $value) { $value = $DefaultValue }
        if ($value) { return $value }
        Write-Warning 'A value is required.'
    }
}

function Read-GuidValue {
    param([string]$Prompt, [string]$DefaultValue)
    while ($true) {
        $label = if ($DefaultValue) { "$Prompt [$DefaultValue]" } else { $Prompt }
        $value = (Read-Host $label).Trim()
        if (-not $value) { $value = $DefaultValue }
        $identifier = [guid]::Empty
        if ([guid]::TryParse($value, [ref]$identifier) -and $identifier -ne [guid]::Empty) { return $identifier.ToString() }
        Write-Warning 'Enter a non-empty GUID.'
    }
}

function Read-YesNoValue {
    param([string]$Prompt, [bool]$DefaultValue = $false)
    $default = if ($DefaultValue) { 'Y' } else { 'N' }
    while ($true) {
        $value = (Read-Host "$Prompt (Y/N) [$default]").Trim()
        if (-not $value) { return $DefaultValue }
        if ($value -match '^(?i)y(es)?$') { return $true }
        if ($value -match '^(?i)n(o)?$') { return $false }
        Write-Warning 'Enter Y or N.'
    }
}

function ConvertTo-EnvironmentName {
    param([string]$Value)
    $name = ($Value.ToLowerInvariant() -replace '[^a-z0-9-]', '-' -replace '-+', '-').Trim('-')
    if (-not $name) { $name = 'azure-target' }
    return $name.Substring(0, [Math]::Min(32, $name.Length))
}

function Get-CurrentUserObjectId {
    param([string]$TenantId)
    try {
        $accountOutput = & az account show --output json 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $accountOutput) { return $null }
        $account = ($accountOutput -join "`n") | ConvertFrom-Json -AsHashtable
        if ($account['tenantId'] -ne $TenantId -or $account['user']['type'] -ne 'user') { return $null }
        $userOutput = & az ad signed-in-user show --query id --output tsv 2>$null
        $identifier = [guid]::Empty
        if ($LASTEXITCODE -eq 0 -and [guid]::TryParse(($userOutput -join '').Trim(), [ref]$identifier) -and $identifier -ne [guid]::Empty) {
            return $identifier.ToString()
        }
    } catch { return $null }
    return $null
}

function Read-Target {
    $account = $null
    try {
        $accountOutput = & az account show --output json 2>$null
        if ($LASTEXITCODE -eq 0 -and $accountOutput) { $account = ($accountOutput -join "`n") | ConvertFrom-Json -AsHashtable }
    } catch { $account = $null }
    $tenantDefault = $null
    $subscriptionDefault = $null
    if ($account -is [System.Collections.IDictionary]) {
        $identifier = [guid]::Empty
        if ([guid]::TryParse([string]$account['tenantId'], [ref]$identifier) -and $identifier -ne [guid]::Empty) { $tenantDefault = $identifier.ToString() }
        if ([guid]::TryParse([string]$account['id'], [ref]$identifier) -and $identifier -ne [guid]::Empty) { $subscriptionDefault = $identifier.ToString() }
    }
    $displayName = Read-RequiredValue 'Target display name'
    $tenantId = Read-GuidValue 'Tenant ID' $tenantDefault
    $subscriptionId = Read-GuidValue 'Subscription ID' $subscriptionDefault
    $environmentName = Read-RequiredValue 'azd environment name' (ConvertTo-EnvironmentName $displayName)
    $location = Read-RequiredValue 'Azure location' 'centralus'
    $prefix = Read-RequiredValue 'Resource prefix (3-10 lowercase letters/digits, starting with a letter)' 'hmhome'
    $resourceGroupName = Read-RequiredValue 'Azure resource group name' "$prefix-rg"
    $appRegistrationName = Read-RequiredValue 'App registration name' "$prefix-apphm"
    $allowedUser = Read-GuidValue 'Allowed user object ID in this tenant' (Get-CurrentUserObjectId $tenantId)
    $customDomain = ConvertTo-SetupCustomDomain (Read-Host 'Custom subdomain (optional, e.g. app.example.com)')
    $target = @{
        displayName = $displayName; purpose = 'consumer'; tenantId = $tenantId
        subscriptionId = $subscriptionId; environmentName = $environmentName
        location = $location; prefix = $prefix; resourceGroupName = $resourceGroupName
        appRegistrationName = $appRegistrationName; allowedUserObjectId = $allowedUser; customDomainName = $customDomain
    }
    Assert-SetupTarget -Target $target -Purpose consumer -AllowMissingImage
    return $target
}

function Get-TargetCatalog {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return @() }
    $catalog = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
    if ($catalog -isnot [System.Collections.IDictionary]) { throw 'Consumer profile must be a target catalog.' }
    if ($catalog.Contains('targets')) {
        $targets = @($catalog.targets)
    } elseif ($catalog['purpose'] -eq 'consumer') {
        $targets = @($catalog)
    } else { throw 'Consumer profile must contain a targets array.' }
    foreach ($target in $targets) {
        if ($target -isnot [System.Collections.IDictionary]) { throw 'Consumer catalog contains an invalid target.' }
        if (-not $target['purpose']) { $target['purpose'] = 'consumer' }
        if ($target['purpose'] -ne 'consumer') { throw 'Consumer catalog contains a maintainer target.' }
        if (-not $target['displayName']) { $target['displayName'] = $target['environmentName'] }
    }
    return $targets
}

function Save-TargetCatalog {
    param([string]$Path, [AllowEmptyCollection()][object[]]$Targets)
    $parent = Split-Path -Parent $Path
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $temporaryPath = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        @{ version = 1; targets = @($Targets) } | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $temporaryPath -Encoding utf8NoBOM
        Move-Item -LiteralPath $temporaryPath -Destination $Path -Force
    }
    finally { if (Test-Path -LiteralPath $temporaryPath) { Remove-Item -LiteralPath $temporaryPath -Force } }
}

function Select-Target {
    param([AllowEmptyCollection()][object[]]$Targets)
    while ($true) {
        Write-Host 'Choose an Azure target:'
        for ($index = 0; $index -lt $Targets.Count; $index++) {
            $target = $Targets[$index]
            Write-Host "$($index + 1). $($target.displayName) | tenant $($target.tenantId) | subscription $($target.subscriptionId) | azd env $($target.environmentName) | resource group $($target['resourceGroupName'])"
        }
        Write-Host 'A. Add another target'
        Write-Host 'Q. Quit'
        $selection = (Read-Host 'Selection').Trim()
        if ($selection -match '^(?i)q$') { return $null }
        if ($selection -match '^(?i)a$') { return Read-Target }
        $selectedIndex = 0
        if ([int]::TryParse($selection, [ref]$selectedIndex) -and $selectedIndex -ge 1 -and $selectedIndex -le $Targets.Count) { return $Targets[$selectedIndex - 1] }
        Write-Warning 'Choose a target number, A, or Q.'
    }
}

function Complete-ConsumerTarget {
    param([System.Collections.IDictionary]$Target)
    if (-not $Target['resourceGroupName']) { $Target['resourceGroupName'] = Read-RequiredValue 'Azure resource group name' "$($Target.prefix)-rg" }
    if (-not $Target['appRegistrationName']) { $Target['appRegistrationName'] = Read-RequiredValue 'App registration name' "$($Target.prefix)-apphm" }
    if (-not $Target['allowedUserObjectId']) { $Target['allowedUserObjectId'] = Read-GuidValue 'Allowed user object ID in this tenant' (Get-CurrentUserObjectId $Target['tenantId']) }
    if ($Target['enablePrivateNetworking']) {
        throw 'Private networking is not implemented by the current infrastructure.'
    }
    $Target['customDomainName'] = ConvertTo-SetupCustomDomain $Target['customDomainName']
    return $Target
}

function Confirm-TargetDeployment {
    param([System.Collections.IDictionary]$Target)
    Write-Host 'Deployment target:'
    Write-Host "  azd environment : $($Target.environmentName)"
    Write-Host "  Resource prefix : $($Target.prefix)"
    Write-Host "  Resource group  : $($Target.resourceGroupName)"
    Write-Host 'Deployment creates billable resources. SQLite updates interrupt service; serialize deployments.'
    return Read-YesNoValue 'Run azd up for this target?'
}

function Invoke-ConsumerPreProvision {
    param([string]$RepositoryPath)
    & "$RepositoryPath/Deployment/Before-Provision.ps1"
}

function Resolve-TargetResourceGroupName {
    param([System.Collections.IDictionary]$Target, [string]$RepositoryPath)
    $configPath = Join-Path $RepositoryPath ".azure/$($Target.environmentName)/config.json"
    if (-not (Test-Path -LiteralPath $configPath)) { return $Target }
    $config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json -AsHashtable
    $configured = $null
    if ($config['infra'] -and $config.infra['parameters']) { $configured = $config.infra.parameters['resourceGroupName'] }
    if ($configured -and $configured -ne $Target.resourceGroupName) {
        Write-Warning "Profile resource group differs from the existing azd configuration '$configured'."
        $resolved = Read-RequiredValue 'Azure resource group name' $configured
        if ($resolved -ne $configured) { throw 'Use a new azd environment to change its resource group.' }
        $Target['resourceGroupName'] = $resolved
    }
    return $Target
}

function Invoke-VersionOnlyUpdate {
    [CmdletBinding(SupportsShouldProcess)]
    param([string]$RepositoryPath)
    $environments = @((Invoke-SetupCommand azd @('env', 'list', '--output', 'json') -join "`n") | ConvertFrom-Json)
    if ($environments.Count -eq 0) { throw 'No existing azd environments were found. Run full setup first.' }
    if ($environments.Count -eq 1) {
        $environmentName = $environments[0].Name
        Write-Host "Automatically selected the only azd environment: $environmentName"
    } else {
        Write-Host 'Choose an existing azd environment:'
        for ($index = 0; $index -lt $environments.Count; $index++) { Write-Host "$($index + 1). $($environments[$index].Name)" }
        while ($true) {
            $selectedIndex = 0
            if ([int]::TryParse((Read-Host 'Selection').Trim(), [ref]$selectedIndex) -and $selectedIndex -ge 1 -and $selectedIndex -le $environments.Count) {
                $environmentName = $environments[$selectedIndex - 1].Name
                break
            }
            Write-Warning 'Choose an environment number.'
        }
    }
    $null = Invoke-SetupCommand azd @('env', 'select', $environmentName)
    $environment = Get-SetupEnvironment
    $subscriptionId = [string]$environment['AZURE_SUBSCRIPTION_ID']
    $resourceGroupName = [string]$environment['RESOURCE_GROUP']
    $containerAppName = [string]$environment['CONTAINER_APP_NAME']
    $identifier = [guid]::Empty
    if (-not [guid]::TryParse($subscriptionId, [ref]$identifier) -or $identifier -eq [guid]::Empty -or
        $resourceGroupName -notmatch '^[a-zA-Z0-9_().-]{1,90}$' -or $resourceGroupName.EndsWith('.') -or
        $containerAppName -notmatch '^[a-z][a-z0-9-]{0,30}[a-z0-9]$') {
        throw 'The environment must have valid subscription, resource group, and Container App outputs from full setup.'
    }
    $arguments = @('--name', $containerAppName, '--resource-group', $resourceGroupName, '--subscription', $subscriptionId)
    $app = Invoke-AzureJson (@('containerapp', 'show') + $arguments)
    try { $group = Invoke-AzureJson @('group', 'show', '--name', $resourceGroupName, '--subscription', $subscriptionId) }
    catch { throw "Could not read resource group '$resourceGroupName'. Check Azure sign-in, subscription, and read permissions. $($_.Exception.Message)" }
    if ($group.tags['application'] -ne 'eklee-home-maintenance' -or $group.tags['azd-env-name'] -ne $environmentName) { throw 'Selected environment does not own this application resource group.' }
    $infraRevision = 0
    if ([string]$group.tags['infraRevision'] -cnotmatch '\A[1-9][0-9]{0,8}\z') {
        throw "Resource group '$resourceGroupName' has no valid infraRevision tag. Run Full setup before a version-only update."
    }
    $infraRevision = [int]$group.tags['infraRevision']
    $containers = @($app.properties.template.containers | Where-Object { $_.name -eq 'home-maintenance' })
    if ($containers.Count -ne 1 -or $app.properties.template.scale.minReplicas -notin @(0, 1) -or $app.properties.template.scale.maxReplicas -ne 1) { throw 'Expected the home-maintenance container with minimum replicas zero or one and maximum replicas one.' }
    $schedulerArguments = $null
    if (@($containers[0].env | Where-Object { $_.name -ceq 'EmailReminders__Enabled' -and $_.value -ceq 'true' }).Count -gt 0) {
        $jobName = [string]$environment['REMINDER_JOB_NAME']
        if ($jobName -notmatch '^[a-z][a-z0-9-]{0,30}[a-z0-9]$') { throw 'The environment must have a valid reminder job output from full setup.' }
        $schedulerArguments = @('--name', $jobName, '--resource-group', $resourceGroupName, '--subscription', $subscriptionId)
        $job = Invoke-AzureJson (@('containerapp', 'job', 'show') + $schedulerArguments)
        $scheduler = @($job.properties.template.containers | Where-Object { $_.name -ceq 'scheduler' })
        $hostSettings = @($scheduler.env | Where-Object { $_.name -ceq 'SCHEDULER_API_HOST' })
        if ($scheduler.Count -ne 1 -or $hostSettings.Count -ne 1 -or
            $hostSettings[0].value -cne $app.properties.configuration.ingress.fqdn -or
            $job.properties.configuration.triggerType -cne 'Schedule' -or
            ($scheduler[0].command -join '|') -cne '/bin/sh' -or
            ($scheduler[0].args -join '|') -cne '/app/invoke-scheduled-jobs.sh') {
            throw 'The reminder scheduler does not match the selected application.'
        }
    }
    Write-Host "Environment: $environmentName | subscription: $subscriptionId | resource group: $resourceGroupName | Container App: $containerAppName"
    . "$RepositoryPath/Deployment/resolve-container-image.ps1"
    $currentImage = [string]$containers[0].image
    $currentVersion = 'unknown'
    try {
        $currentLabels = Get-ContainerImageLabels -Image $currentImage
        if ($currentLabels['org.opencontainers.image.version'] -cmatch '\A[0-9]+(?:\.[0-9]+){1,2}\z') {
            $currentVersion = $currentLabels['org.opencontainers.image.version']
        }
    } catch { }
    Write-Host "Current app version: $currentVersion | image: $currentImage | infrastructure revision: $infraRevision"
    $image = Resolve-ContainerImage -Path $RepositoryPath -ReadOnly
    try { $labels = Get-ContainerImageLabels -Image $image }
    catch { throw "Could not verify the selected image's infrastructure requirement. Check GHCR access and retry. $($_.Exception.Message)" }
    $requiredRevision = [string]$labels['io.eklee.home-maintenance.minimum-infra-revision']
    if ($requiredRevision -cnotmatch '\A[1-9][0-9]{0,8}\z') {
        throw 'The selected image has no valid infrastructure requirement. Version-only updates require a compatible published image with revision metadata.'
    }
    if ($infraRevision -lt [int]$requiredRevision) {
        throw "The selected image requires infrastructure revision $requiredRevision; deployed revision is $infraRevision. Run Full setup with a compatible setup checkout."
    }
    Write-Host "Selected image requires infrastructure revision $requiredRevision. Compatibility check passed."
    if ($PSCmdlet.ShouldProcess($containerAppName, 'Stop old replicas and update application and enabled scheduler images (downtime)')) {
        Stop-SetupRevisions -ContainerAppName $containerAppName -ResourceGroupName $resourceGroupName -SubscriptionId $subscriptionId
        $suffix = "r$([guid]::NewGuid().ToString('N').Substring(0, 20))"
        $null = Invoke-SetupCommand az (@('containerapp', 'update') + $arguments + @('--container-name', 'home-maintenance', '--image', $image, '--revision-suffix', $suffix, '--output', 'none'))
        Assert-SingleSetupRevision -ContainerAppName $containerAppName -ResourceGroupName $resourceGroupName -SubscriptionId $subscriptionId -ExpectedMinimumReplicas $app.properties.template.scale.minReplicas
        if ($null -ne $schedulerArguments) {
            $null = Invoke-SetupCommand az (@('containerapp', 'job', 'update') + $schedulerArguments + @('--container-name', 'scheduler', '--image', $image, '--output', 'none'))
        }
        $null = Invoke-SetupCommand azd @('env', 'set', 'CONTAINER_IMAGE', $image)
        Write-Host 'Application and enabled scheduler images updated.'
    }
}

function Invoke-ConsumerSetup {
    [CmdletBinding(SupportsShouldProcess)]
    param([string]$Path, [string]$RepositoryPath, [switch]$EnableEmailReminders)
    $mode = Read-SetupMode
    if ($mode -eq 'Quit') { Write-Host 'Cancelled.'; return }
    foreach ($command in @('az', 'azd', 'git')) { Get-Command $command -ErrorAction Stop | Out-Null }
    Push-Location $RepositoryPath
    try {
        if ($mode -eq 'VersionOnly') {
            if ($EnableEmailReminders) { throw 'EnableEmailReminders requires full setup.' }
            Invoke-VersionOnlyUpdate -RepositoryPath $RepositoryPath -WhatIf:$WhatIfPreference; return
        }
        $targets = @(Get-TargetCatalog -Path $Path)
        if ($targets.Count -eq 0) {
            Write-Host 'No targets found. Add your tenant and subscription targets.'
            do {
                $targets += Read-Target
                if (-not $WhatIfPreference) { Save-TargetCatalog -Path $Path -Targets $targets }
            } while (Read-YesNoValue 'Add another target?')
        }
        $target = Select-Target -Targets $targets
        if ($null -eq $target) { Write-Host 'Cancelled.'; return }
        $target = Complete-ConsumerTarget $target
        Assert-SetupTarget -Target $target -Purpose consumer -AllowMissingImage
        $target = Resolve-TargetResourceGroupName -Target $target -RepositoryPath $RepositoryPath
        Assert-SetupTarget -Target $target -Purpose consumer -AllowMissingImage
        if ($EnableEmailReminders) { $target['reminderCadenceHours'] = Read-ReminderCadence $target['reminderCadenceHours'] }
        if (@($targets | Where-Object { $_.tenantId -eq $target.tenantId -and $_.subscriptionId -eq $target.subscriptionId -and $_.environmentName -eq $target.environmentName }).Count -eq 0) { $targets += $target }
        if ($WhatIfPreference) {
            $null = $PSCmdlet.ShouldProcess($target.environmentName, 'Prepare azd, select a release, confirm, and run azd up')
            return
        }
        Save-TargetCatalog -Path $Path -Targets $targets
        Connect-ToTarget -Target $target
        Write-Host "Preparing azd environment '$($target.environmentName)'..."
        Set-AzdEnvironment -Target $target -RepositoryPath $RepositoryPath
        Write-Host 'Looking up published application releases...'
        . "$RepositoryPath/Deployment/resolve-container-image.ps1"
        $target['containerImage'] = Resolve-ContainerImage -Path $RepositoryPath
        Assert-SetupTarget $target consumer
        Save-TargetCatalog -Path $Path -Targets $targets
        if (-not (Confirm-TargetDeployment $target)) { Write-Host 'Cancelled.'; return }
        if ($PSCmdlet.ShouldProcess($target.environmentName, 'Run azd up')) {
            $flag = if ($EnableEmailReminders) { 'true' } else { 'false' }
            $null = Invoke-SetupCommand azd @('env', 'set', 'ENABLE_EMAIL_REMINDERS', $flag)
            Invoke-ConsumerPreProvision -RepositoryPath $RepositoryPath
            & azd up
            if ($LASTEXITCODE -ne 0) { throw "azd failed (exit $LASTEXITCODE). Setup stopped." }
            Set-SetupStorageAccess -Target $target
            Set-SetupInfraRevision -Target $target -RepositoryPath $RepositoryPath
        }
    }
    finally { Pop-Location }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { Invoke-ConsumerSetup -Path $ProfilePath -RepositoryPath $PSScriptRoot -EnableEmailReminders:$EnableEmailReminders -WhatIf:$WhatIfPreference }
    catch { Write-Error "Setup failed: $($_.Exception.Message)"; exit 1 }
}