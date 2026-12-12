#Requires -Version 7.4
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$ProfilePath = (Join-Path $HOME '.eklee-home-maintenance/setup-dev.json'),
    [switch]$E2eOnly,
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
    [string]$GitHubRepository
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Setup-Common.ps1"
$repositoryPath = Split-Path -Parent $PSScriptRoot
$exists = Test-Path -LiteralPath $ProfilePath
$target = if ($exists) {
    $profile = Get-Content -LiteralPath $ProfilePath -Raw | ConvertFrom-Json -AsHashtable
    if ($profile -isnot [System.Collections.IDictionary]) { throw 'Profile must contain exactly one target object.' }
    $profile
} else { @{} }
if ($target['purpose'] -and $target['purpose'] -ne 'maintainer') { throw 'Use a dedicated maintainer profile; do not reuse another deployment''s resources.' }
if ($E2eOnly) {
    if ($target['purpose'] -ne 'maintainer' -or -not $target['tenantId'] -or -not $target['appRegistrationName']) {
        throw 'E2eOnly requires an existing maintainer profile with tenantId and appRegistrationName.'
    }
    if ($PSCmdlet.ShouldProcess($GitHubRepository, 'Configure Entra and GitHub runner-e2e access')) {
        Set-MaintainerE2eIdentity -Target $target -Repository $GitHubRepository
    }
    return
}
$changed = -not $exists -or -not $target['purpose']
$cadence = Read-ReminderCadence $target['reminderCadenceHours']
if ([string]$target['reminderCadenceHours'] -cne $cadence) { $changed = $true }
$target['reminderCadenceHours'] = $cadence
$target['purpose'] = 'maintainer'
$account = $null
if (-not $target['tenantId'] -or -not $target['subscriptionId'] -or -not $target['allowedUserObjectId']) {
    try {
        $accountOutput = & az account show --output json 2>$null
        if ($LASTEXITCODE -eq 0 -and $accountOutput) { $account = ($accountOutput -join "`n") | ConvertFrom-Json -AsHashtable }
    } catch { $account = $null }
}
$tenantDefault = if ($account -is [System.Collections.IDictionary]) { [string]$account['tenantId'] } else { '' }
$subscriptionDefault = if ($account -is [System.Collections.IDictionary]) { [string]$account['id'] } else { '' }
$consumerPath = Join-Path $HOME '.eklee-home-maintenance/setup.json'
$consumers = @()
if (Test-Path -LiteralPath $consumerPath) {
    $catalog = Get-Content -LiteralPath $consumerPath -Raw | ConvertFrom-Json -AsHashtable
    if ($catalog -isnot [System.Collections.IDictionary]) { throw 'Consumer profile must be a target catalog.' }
    if ($catalog.Contains('targets')) { $consumers = @($catalog['targets']) }
    elseif ($catalog['purpose'] -eq 'consumer') { $consumers = @($catalog) }
    else { throw 'Consumer profile must contain a targets array.' }
    foreach ($consumer in $consumers) {
        if ($consumer -isnot [System.Collections.IDictionary] -or ($consumer['purpose'] -and $consumer['purpose'] -ne 'consumer')) {
            throw 'Consumer catalog contains an invalid target.'
        }
    }
}
foreach ($field in @(
    @{ name = 'tenantId'; label = 'Tenant ID'; default = $tenantDefault },
    @{ name = 'subscriptionId'; label = 'Subscription ID'; default = $subscriptionDefault },
    @{ name = 'environmentName'; label = 'Dedicated azd environment name' },
    @{ name = 'location'; label = 'Azure location' },
    @{ name = 'prefix'; label = 'Dedicated resource prefix' },
    @{ name = 'resourceGroupName'; label = 'Dedicated resource group name' },
    @{ name = 'appRegistrationName'; label = 'Dedicated app registration name' },
    @{ name = 'allowedUserObjectId'; label = 'Allowed user object ID in this tenant' }
)) {
    if ([string]::IsNullOrWhiteSpace([string]$target[$field.name])) {
        $matches = @($consumers | Where-Object { $_['tenantId'] -eq $target['tenantId'] -and $_['subscriptionId'] -eq $target['subscriptionId'] })
        if ($matches.Count -eq 1 -and $field.name -in @('location', 'allowedUserObjectId')) {
            $field['default'] = $matches[0][$field.name]
        }
        if ($field.name -eq 'resourceGroupName' -and $target['prefix']) { $field['default'] = "$($target['prefix'])-rg" }
        if ($field.name -eq 'appRegistrationName' -and $target['prefix']) { $field['default'] = "$($target['prefix'])-apphm" }
        if ($field.name -eq 'allowedUserObjectId' -and -not $field['default'] -and
            $account -is [System.Collections.IDictionary] -and $account['tenantId'] -eq $target['tenantId'] -and
            $account['user'] -is [System.Collections.IDictionary] -and $account['user']['type'] -eq 'user') {
            try {
                $userOutput = & az ad signed-in-user show --query id --output tsv 2>$null
                if ($LASTEXITCODE -eq 0) { $field['default'] = ($userOutput -join '').Trim() }
            } catch { }
        }
        $label = if ($field['default']) { "$($field.label) [$($field['default'])]" } else { $field.label }
        $value = Read-Host $label
        if ([string]::IsNullOrWhiteSpace($value)) { $value = $field['default'] }
        if ([string]::IsNullOrWhiteSpace($value)) { throw "Profile requires '$($field.name)'." }
        $target[$field.name] = $value.Trim()
        $changed = $true
    }
}
if (-not $target['customDevDomainName'] -and $target['customDomainName']) {
    $target['customDevDomainName'] = $target['customDomainName']
    $changed = $true
}
foreach ($domain in @(
    @{ name = 'customDevDomainName'; label = 'Main/dev custom subdomain' },
    @{ name = 'customReleaseDomainName'; label = 'Release custom subdomain' },
    @{ name = 'customBranchDomainName'; label = 'Branch custom subdomain' }
)) {
    if ([string]::IsNullOrWhiteSpace([string]$target[$domain.name])) {
        $value = Read-Host $domain.label
        if ([string]::IsNullOrWhiteSpace($value)) { throw "Profile requires '$($domain.name)'." }
        $target[$domain.name] = ConvertTo-SetupCustomDomain $value
        $changed = $true
    }
}
$domains = @('customDevDomainName', 'customReleaseDomainName', 'customBranchDomainName' | ForEach-Object { ConvertTo-SetupCustomDomain $target[$_] })
if (@($domains | Select-Object -Unique).Count -ne 3) { throw 'Maintainer custom subdomains must be distinct.' }
if ($target['customDomainName'] -cne $domains[0]) { $changed = $true }
$target['customDomainName'] = $domains[0]
foreach ($consumer in $consumers) {
    if ($consumer['environmentName'] -eq $target['environmentName'] -or
        ($consumer['subscriptionId'] -eq $target['subscriptionId'] -and $consumer['resourceGroupName'] -eq $target['resourceGroupName']) -or
        ($consumer['subscriptionId'] -eq $target['subscriptionId'] -and $consumer['prefix'] -eq $target['prefix']) -or
        ($consumer['tenantId'] -eq $target['tenantId'] -and $consumer['appRegistrationName'] -eq $target['appRegistrationName'])) {
        throw 'Maintainer setup must use a separate environment, resource group, prefix, and app registration from consumer targets.'
    }
}
if (-not $WhatIfPreference) {
    . "$PSScriptRoot/resolve-container-image.ps1"
    $resolvedImage = Resolve-LatestStableContainerImage -Path $repositoryPath
    $imageChanged = $target['containerImage'] -cne $resolvedImage.Image
    Write-Host "Latest stable release: $($resolvedImage.Version). Image digest changed: $imageChanged."
    if ($imageChanged) { $changed = $true }
    $target['containerImage'] = $resolvedImage.Image
}
Assert-SetupTarget -Target $target -Purpose maintainer -AllowMissingImage:$WhatIfPreference
if ($changed -and $PSCmdlet.ShouldProcess($ProfilePath, 'Save maintainer profile')) {
    $parent = Split-Path -Parent $ProfilePath
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $temporaryPath = "$ProfilePath.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $target | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $temporaryPath -Encoding utf8NoBOM
        Move-Item -LiteralPath $temporaryPath -Destination $ProfilePath -Force
    }
    finally { if (Test-Path -LiteralPath $temporaryPath) { Remove-Item -LiteralPath $temporaryPath -Force } }
}
if ($PSCmdlet.ShouldProcess("$($target.environmentName) / $GitHubRepository", 'Deploy main, release, and branch apps with email reminder schedulers and configure GitHub OIDC')) {
    Get-Command gh -ErrorAction Stop | Out-Null
    Invoke-SetupDeployment -Target $target -RepositoryPath $repositoryPath
    Push-Location $repositoryPath
    try {
        Set-MaintainerIdentity -Target $target -Repository $GitHubRepository
        Set-MaintainerE2eIdentity -Target $target -Repository $GitHubRepository
        Set-SetupInfraRevision -Target $target -RepositoryPath $repositoryPath
    }
    finally { Pop-Location }
}