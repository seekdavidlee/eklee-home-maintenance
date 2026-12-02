#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../Setup.ps1"

$commands = [System.Collections.Generic.List[string]]::new()
$responses = [System.Collections.Generic.Queue[string]]::new()
$mockTarget = @{
    displayName = 'Consumer'; purpose = 'consumer'; tenantId = '11111111-1111-1111-1111-111111111111'
    subscriptionId = '22222222-2222-2222-2222-222222222222'; environmentName = 'consumer'
    location = 'eastus'; prefix = 'hmtest'; resourceGroupName = 'hmtest-rg'
    appRegistrationName = 'hmtest'; allowedUserObjectId = '33333333-3333-3333-3333-333333333333'
}
$mockValues = @{
    AZURE_SUBSCRIPTION_ID = $mockTarget.subscriptionId; RESOURCE_GROUP = $mockTarget.resourceGroupName
    CONTAINER_APP_NAME = 'hmtest-app'
}
$mockEnvironments = @(@{ Name = 'consumer' })
$networkMode = 'valid'
$failedCommand = ''
$manifestFailures = 0
$draining = $false
$accountOutput = $null
$userOutput = $null
$prompts = [System.Collections.Generic.List[string]]::new()

function Read-Host {
    param([string]$Prompt)
    $prompts.Add($Prompt)
    if ($responses.Count -eq 0) { throw "Unexpected prompt: $Prompt" }
    return $responses.Dequeue()
}

function az {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
    $output = if (($Arguments -join ' ') -like 'ad signed-in-user show*') { $userOutput } else { $accountOutput }
    $global:LASTEXITCODE = if ($output) { 0 } else { 1 }
    return $output
}

function Invoke-SetupCommand {
    param([string]$Command, [string[]]$Arguments)
    $commands.Add("$Command $($Arguments -join ' ')")
    if ("$Command $($Arguments[0])" -eq $failedCommand) { throw 'Simulated command failure.' }
    if (($Arguments -join ' ') -eq 'env list --output json') { return ConvertTo-Json -InputObject $mockEnvironments }
}

function Get-SetupEnvironment { return $mockValues }
function Invoke-AzureJson {
    param([string[]]$Arguments)
    $commands.Add("az $($Arguments -join ' ')")
    switch ($Arguments[0..1] -join ' ') {
        'group show' { return @{ tags = @{ application = 'eklee-home-maintenance'; 'azd-env-name' = 'consumer' } } }
        'containerapp show' { return @{ properties = @{ template = @{ scale = @{ minReplicas = 1; maxReplicas = 1 }; containers = @(@{ name = 'home-maintenance' }) } } } }
        default { throw "Unexpected Azure JSON command: $Arguments" }
    }
}
function Connect-ToTarget { param($Target); $commands.Add('connect') }
function Set-AzdEnvironment { param($Target, $RepositoryPath); $commands.Add('prepare') }
function Invoke-ConsumerPreProvision { param($RepositoryPath); $commands.Add('preprovision') }
function azd {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
    $commands.Add("azd $($Arguments -join ' ')")
    $global:LASTEXITCODE = 0
}
function Stop-SetupRevisions {
    param($ContainerAppName, $ResourceGroupName, $SubscriptionId)
    $commands.Add('stop-old-replicas')
    if ($draining) { throw 'Old replicas are still shutting down.' }
}
function Assert-SingleSetupRevision { param($ContainerAppName, $ResourceGroupName, $SubscriptionId); $commands.Add('verify-single-revision') }
function git {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
    $global:LASTEXITCODE = 0
    return 'https://github.com/example/home-maintenance.git'
}
function Invoke-RestMethod {
    param([string]$Uri, $Headers)
    $commands.Add('http-release-or-token')
    if ($Uri -like 'https://api.github.com/*') {
        if ($networkMode -eq 'private') { throw 'Not Found' }
        if ($networkMode -eq 'no-releases') { return @() }
        return @(@{ draft = $false; prerelease = $false; tag_name = '1.2.3' })
    }
    return @{ token = 'synthetic-public-pull-token' }
}
function gh {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
    $commands.Add("gh $($Arguments -join ' ')")
    $global:LASTEXITCODE = 0
    return '[{"draft":false,"prerelease":false,"tag_name":"1.2.3"}]'
}
function Invoke-WebRequest {
    param([string]$Uri, $Headers)
    $commands.Add('http-manifest')
    if ($script:manifestFailures -gt 0) { $script:manifestFailures--; throw 'Synthetic registry failure.' }
    return @{ StatusCode = 200; Headers = @{ 'docker-content-digest' = $(if ($networkMode -ne 'invalid') { 'sha256:' + ('a' * 64) } else { 'invalid' }) } }
}

$temporaryFile = New-TemporaryFile
$testRepository = Split-Path -Parent $PSScriptRoot
try {
    $accountOutput = @{ tenantId = $mockTarget.tenantId; id = $mockTarget.subscriptionId; user = @{ type = 'user' } } | ConvertTo-Json -Compress
    $userOutput = $mockTarget.allowedUserObjectId
    foreach ($answer in @('Current account', '', '', 'current-account', 'eastus', 'hmtest', 'hmtest-rg', 'hmtest-app', '', '')) { $responses.Enqueue($answer) }
    $target = Read-Target
    if ($target.tenantId -ne $mockTarget.tenantId -or $target.subscriptionId -ne $mockTarget.subscriptionId -or
        $target.allowedUserObjectId -ne $mockTarget.allowedUserObjectId -or
        -not $prompts.Contains("Tenant ID [$($mockTarget.tenantId)]") -or -not $prompts.Contains("Subscription ID [$($mockTarget.subscriptionId)]") -or
        -not $prompts.Contains("Allowed user object ID in this tenant [$($mockTarget.allowedUserObjectId)]")) { throw 'Current Azure account defaults were not used.' }
    if (Get-CurrentUserObjectId '44444444-4444-4444-4444-444444444444') { throw 'Defaulted a user from a different tenant.' }
    $userOutput = 'invalid'
    if (Get-CurrentUserObjectId $mockTarget.tenantId) { throw 'Accepted an invalid user object ID.' }
    $userOutput = $null
    $accountOutput = $null
    $prompts.Clear()
    $mockTarget | ConvertTo-Json | Set-Content -LiteralPath $temporaryFile.FullName
    $targets = @(Get-TargetCatalog $temporaryFile.FullName)
    if ($targets.Count -ne 1) { throw 'Single-target migration failed.' }
    Save-TargetCatalog $temporaryFile.FullName $targets
    if (@(Get-TargetCatalog $temporaryFile.FullName).Count -ne 1) { throw 'Catalog round-trip failed.' }

    $responses.Enqueue('Q')
    $commands.Clear()
    Invoke-ConsumerSetup -Path $temporaryFile.FullName -RepositoryPath $testRepository
    if ($commands.Count -ne 0) { throw 'Quit executed external commands.' }

    $responses.Enqueue('1'); $responses.Enqueue('1')
    $commands.Clear()
    $before = Get-Content $temporaryFile.FullName -Raw
    Invoke-ConsumerSetup -Path $temporaryFile.FullName -RepositoryPath $testRepository -WhatIf
    if ($commands.Count -ne 0 -or (Get-Content $temporaryFile.FullName -Raw) -ne $before) { throw 'Full WhatIf changed state.' }

    $newCatalog = "$($temporaryFile.FullName).new"
    foreach ($answer in @('1', 'First consumer', $mockTarget.tenantId, $mockTarget.subscriptionId,
            'first-consumer', 'eastus', 'hmfirst', 'hmfirst-rg', 'hmfirst-app', $mockTarget.allowedUserObjectId, '', 'N', '1')) {
        $responses.Enqueue($answer)
    }
    $commands.Clear()
    Invoke-ConsumerSetup -Path $newCatalog -RepositoryPath $testRepository -WhatIf
    if ($commands.Count -ne 0 -or (Test-Path -LiteralPath $newCatalog)) { throw 'First-time dry run wrote a catalog or called Azure.' }

    foreach ($confirmation in @('N', 'Y')) {
        $responses.Enqueue('1'); $responses.Enqueue('1'); $responses.Enqueue('1'); $responses.Enqueue($confirmation)
        $commands.Clear()
        Invoke-ConsumerSetup -Path $temporaryFile.FullName -RepositoryPath $testRepository -Confirm:$false
        $up = @($commands | Where-Object { $_ -eq 'azd up' }).Count
        if (($confirmation -eq 'Y' -and $up -ne 1) -or ($confirmation -eq 'N' -and $up -ne 0)) { throw 'Deployment confirmation not respected.' }
        if ($confirmation -eq 'Y' -and ($commands.IndexOf('preprovision') -lt 0 -or $commands.IndexOf('preprovision') -gt $commands.IndexOf('azd up'))) { throw 'Pre-provisioning did not run before azd up.' }
        if ($confirmation -eq 'N' -and $commands.Contains('preprovision')) { throw 'Pre-provisioning ran without confirmation.' }
        if ($commands.IndexOf('connect') -gt $commands.IndexOf('prepare')) { throw 'Environment prepared before sign-in.' }
    }

    $commands.Clear()
    Invoke-VersionOnlyUpdate -RepositoryPath $testRepository -WhatIf
    if (@($commands | Where-Object { $_ -like 'http-*' -or $_ -like '*update*' -or $_ -eq 'stop-old-replicas' }).Count -gt 0) { throw 'Version-only WhatIf mutated state or resolved an image.' }

    $mockEnvironments = @(@{ Name = 'another-environment' }, @{ Name = 'consumer' })
    $responses.Enqueue('2')
    $commands.Clear()
    Invoke-VersionOnlyUpdate -RepositoryPath $testRepository -WhatIf
    if (@($commands | Where-Object { $_ -eq 'azd env select consumer' }).Count -ne 1) { throw 'Selected the wrong existing environment.' }
    $mockEnvironments = @()
    $rejected = $false
    try { Invoke-VersionOnlyUpdate -RepositoryPath $testRepository -WhatIf } catch { $rejected = $_.Exception.Message -like '*No existing azd environments*' }
    if (-not $rejected) { throw 'Image-only update accepted missing environments.' }
    $mockEnvironments = @(@{ Name = 'consumer' })

    $responses.Enqueue('1')
    $commands.Clear()
    Invoke-VersionOnlyUpdate -RepositoryPath $testRepository -Confirm:$false
    if (@($commands | Where-Object { $_ -eq 'azd up' -or $_ -like '*login*' -or $_ -like '* rest *' }).Count -gt 0) { throw 'Image-only update provisioned, signed in, or ran registration hooks.' }
    $update = @($commands | Where-Object { $_ -like 'az containerapp update*' })
    if ($update.Count -ne 1 -or $update[0] -notlike '*--image ghcr.io/example/home-maintenance@sha256:*' -or $update[0] -notlike '*--revision-suffix r*') { throw 'Image update was not pinned or did not force a new revision.' }
    if ($commands.IndexOf('stop-old-replicas') -gt $commands.IndexOf($update[0])) { throw 'Image changed before replicas stopped.' }

    $responses.Enqueue('1')
    $draining = $true
    $commands.Clear()
    $rejected = $false
    try { Invoke-VersionOnlyUpdate -RepositoryPath $testRepository -Confirm:$false } catch { $rejected = $_.Exception.Message -like '*still shutting down*' }
    if (-not $rejected -or @($commands | Where-Object { $_ -like 'az containerapp update*' }).Count -gt 0) { throw 'Draining replicas did not prevent image update.' }
    $draining = $false

    . "$PSScriptRoot/resolve-container-image.ps1"
    $networkMode = 'private'
    $responses.Enqueue('1')
    $commands.Clear()
    $image = Resolve-ContainerImage -Path $testRepository
    if ($image -notlike 'ghcr.io/example/home-maintenance@sha256:*' -or
        -not $commands.Contains('gh api repos/example/home-maintenance/releases?per_page=100')) { throw 'Authenticated release fallback failed.' }
    $networkMode = 'invalid'
    $responses.Enqueue('1')
    $rejected = $false
    try { Resolve-ContainerImage -Path $testRepository } catch { $rejected = $_.Exception.Message -like '*valid SHA-256*' }
    if (-not $rejected) { throw 'Invalid manifest digest accepted.' }
    $networkMode = 'no-releases'
    foreach ($answer in @('', 'y')) { $responses.Enqueue($answer) }
    $commands.Clear()
    function Get-Command { param($Name); return $Name }
    $image = Resolve-ContainerImage -Path $testRepository
    if (-not $commands.Contains("docker build --platform linux/amd64 --target runtime --tag ghcr.io/example/home-maintenance:0.1 $testRepository") -or
        -not $commands.Contains('docker push ghcr.io/example/home-maintenance:0.1') -or
        $image -ne ('ghcr.io/example/home-maintenance@sha256:' + ('a' * 64))) { throw 'Initial image was not built, pushed, and resolved.' }
    $manifestFailures = 1
    foreach ($answer in @('1', 'y', 'y')) { $responses.Enqueue($answer) }
    $commands.Clear()
    $image = Resolve-ContainerImage -Path $testRepository
    if (@($commands | Where-Object { $_ -eq 'http-manifest' }).Count -ne 2 -or $image -notlike 'ghcr.io/example/home-maintenance@sha256:*') { throw 'Failed public lookup was not retried.' }
    $manifestFailures = 1
    foreach ($answer in @('1', 'y', 'n')) { $responses.Enqueue($answer) }
    $commands.Clear()
    $rejected = $false
    try { Resolve-ContainerImage -Path $testRepository } catch { $rejected = $_.Exception.Message -like '*lookup cancelled*' }
    if (-not $rejected -or @($commands | Where-Object { $_ -like 'azd env set CONTAINER_IMAGE*' }).Count -ne 0) { throw 'Cancelled public lookup configured an image.' }
    foreach ($answer in @('2', 'existing-tag')) { $responses.Enqueue($answer) }
    $commands.Clear()
    $image = Resolve-ContainerImage -Path $testRepository
    if (@($commands | Where-Object { $_ -like 'docker *' }).Count -ne 0 -or $image -notlike 'ghcr.io/example/home-maintenance@sha256:*') { throw 'Manual image selection unexpectedly published an image.' }
    foreach ($answer in @('1', 'n')) { $responses.Enqueue($answer) }
    $commands.Clear()
    $rejected = $false
    try { Resolve-ContainerImage -Path $testRepository } catch { $rejected = $_.Exception.Message -like '*publication cancelled*' }
    if (-not $rejected -or @($commands | Where-Object { $_ -like 'docker *' }).Count -ne 0) { throw 'Cancelled publication ran Docker.' }
    foreach ($failure in @('docker build', 'docker push')) {
        $failedCommand = $failure
        foreach ($answer in @('1', 'y')) { $responses.Enqueue($answer) }
        $commands.Clear()
        $rejected = $false
        try { Resolve-ContainerImage -Path $testRepository } catch { $rejected = $_.Exception.Message -like '*Simulated command failure*' }
        if (-not $rejected -or @($commands | Where-Object { $_ -like 'azd env set CONTAINER_IMAGE*' -or $_ -eq 'http-manifest' }).Count -ne 0) { throw "Failure of $failure did not stop image resolution." }
    }
    $failedCommand = ''
    if ($responses.Count -ne 0) { throw 'Expected prompts were skipped.' }
    Write-Output 'Passed: consumer setup, initial image publication and failure handling, digest resolution, deployment confirmation, and version-only updates (offline mocks).'
}
finally { Remove-Item -LiteralPath $temporaryFile.FullName -Force }