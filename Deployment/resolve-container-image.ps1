#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$RepositoryPath = (Split-Path -Parent $PSScriptRoot),
    [string]$Version
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function ConvertFrom-GitHubOrigin {
    param([string]$Origin)
    $match = [regex]::Match($Origin.Trim(), '^(?:https://github\.com/|git@github\.com:)(?<owner>[A-Za-z0-9][A-Za-z0-9-]{0,38})/(?<repository>[A-Za-z0-9][A-Za-z0-9._-]{0,99}?)(?:\.git)?/?$')
    if (-not $match.Success) { throw 'Git origin must be a canonical GitHub HTTPS or SSH repository URL.' }
    $repository = $match.Groups['repository'].Value
    if ($repository.Contains('..') -or $repository.EndsWith('.')) { throw 'Unsupported GitHub repository name.' }
    return "$($match.Groups['owner'].Value.ToLowerInvariant())/$($repository.ToLowerInvariant())"
}

function Read-ReleaseVersion {
    param([string]$Repository, [string]$ExplicitVersion)
    if ($ExplicitVersion) {
        if ($ExplicitVersion -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') { throw 'Explicit release version must be bare MAJOR.MINOR.PATCH.' }
        return $ExplicitVersion
    }
    $headers = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'eklee-home-maintenance-setup'; 'X-GitHub-Api-Version' = '2022-11-28' }
    try { $releases = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/releases?per_page=100" -Headers $headers }
    catch {
        try {
            $releaseJson = & gh api "repos/$Repository/releases?per_page=100" 2>$null
            if ($LASTEXITCODE -ne 0 -or -not $releaseJson) { throw 'GitHub CLI release request failed.' }
            $releases = ($releaseJson -join "`n") | ConvertFrom-Json -NoEnumerate
        } catch { throw 'Could not retrieve GitHub Releases. Check connectivity, API rate limits, and GitHub CLI authentication and repository access.' }
    }
    $versions = @($releases | Where-Object { -not $_.draft -and -not $_.prerelease -and $_.tag_name -match '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' } | Select-Object -First 5 | ForEach-Object tag_name)
    if ($versions.Count -gt 0) {
        Write-Host 'Choose a container image release:'
        for ($index = 0; $index -lt $versions.Count; $index++) { Write-Host "$($index + 1). $($versions[$index])" }
        Write-Host 'M. Enter a release version manually'
        while ($true) {
            $selection = (Read-Host 'Selection').Trim()
            $selectedIndex = 0
            if ([int]::TryParse($selection, [ref]$selectedIndex) -and $selectedIndex -ge 1 -and $selectedIndex -le $versions.Count) { return $versions[$selectedIndex - 1] }
            if ($selection -match '^(?i)m(anual)?$') { break }
            Write-Warning 'Choose a release number or M.'
        }
    } else {
        Write-Host 'No published stable releases were found.'
        Write-Host '1. Build and publish the initial image (tag 0.1)'
        Write-Host '2. Use an existing image tag'
        while ($true) {
            $selection = (Read-Host 'Selection [1]').Trim()
            if (-not $selection -or $selection -eq '1') { return ':build-initial:' }
            if ($selection -eq '2') { break }
            Write-Warning 'Choose 1 or 2.'
        }
    }
    while ($true) {
        $tag = (Read-Host 'Container image release version or manual tag').Trim()
        if ($tag -match '^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$') { return $tag }
        Write-Warning 'Use a valid container tag of at most 128 ASCII letters, digits, underscores, periods, or hyphens.'
    }
}

function Get-ContainerImageDigest {
    param([string]$Repository, [string]$Tag)
    if ($Repository -notmatch '^[a-z0-9-]+/[a-z0-9._-]+$' -or $Tag -notmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$') { throw 'Invalid repository or image tag.' }
    $scope = [uri]::EscapeDataString("repository:${Repository}:pull")
    try {
        $token = Invoke-RestMethod -Uri "https://ghcr.io/token?scope=$scope"
        if (-not $token.token) { throw 'Missing pull token.' }
        $headers = @{
            Authorization = "Bearer $($token.token)"
            Accept = 'application/vnd.oci.image.index.v1+json,application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json,application/vnd.docker.distribution.manifest.list.v2+json'
        }
        $manifest = Invoke-WebRequest -Uri "https://ghcr.io/v2/$Repository/manifests/$Tag" -Headers $headers
    } catch { throw "Could not resolve the public GHCR image. Verify the package/tag exists and is public, and check connectivity. Details: $($_.Exception.Message)" }
    $digests = @($manifest.Headers['docker-content-digest'])
    if ($manifest.StatusCode -ne 200 -or $digests.Count -ne 1 -or $digests[0] -notmatch '^sha256:[a-f0-9]{64}$') { throw 'GHCR did not return exactly one valid SHA-256 image digest.' }
    return [string]$digests[0]
}

function Get-ContainerImageLabels {
    param([string]$Image)
    if ($Image -cnotmatch '\Aghcr\.io/(?<repository>[a-z0-9-]+/[a-z0-9._-]+)@(?<digest>sha256:[a-f0-9]{64})\z') {
        throw 'Expected an immutable GHCR image reference.'
    }
    $repository = $Matches['repository']
    $digest = $Matches['digest']
    $scope = [uri]::EscapeDataString("repository:${repository}:pull")
    $token = Invoke-RestMethod -Uri "https://ghcr.io/token?scope=$scope"
    if (-not $token.token) { throw 'Missing GHCR pull token.' }
    $headers = @{
        Authorization = "Bearer $($token.token)"
        Accept = 'application/vnd.oci.image.index.v1+json,application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json,application/vnd.docker.distribution.manifest.list.v2+json'
    }
    $manifest = Invoke-RestMethod -Uri "https://ghcr.io/v2/$repository/manifests/$digest" -Headers $headers
    if ($manifest.PSObject.Properties['manifests']) {
        $platform = @($manifest.manifests | Where-Object { $_.platform.os -ceq 'linux' -and $_.platform.architecture -ceq 'amd64' })
        if ($platform.Count -ne 1 -or $platform[0].digest -cnotmatch '\Asha256:[a-f0-9]{64}\z') { throw 'Expected one linux/amd64 image manifest.' }
        $manifest = Invoke-RestMethod -Uri "https://ghcr.io/v2/$repository/manifests/$($platform[0].digest)" -Headers $headers
    }
    if (-not $manifest.PSObject.Properties['config'] -or $manifest.config.digest -cnotmatch '\Asha256:[a-f0-9]{64}\z') { throw 'Expected an image configuration digest.' }
    $headers.Remove('Accept')
    $config = Invoke-RestMethod -Uri "https://ghcr.io/v2/$repository/blobs/$($manifest.config.digest)" -Headers $headers
    if ($config -is [string]) { $config = $config | ConvertFrom-Json }
    $labels = @{}
    if ($config.PSObject.Properties['config'] -and $config.config.PSObject.Properties['Labels'] -and $config.config.Labels) {
        foreach ($label in $config.config.Labels.PSObject.Properties) { $labels[$label.Name] = $label.Value }
    }
    return $labels
}

function Resolve-LatestStableContainerImage {
    param([string]$Path)
    $origin = & git -C $Path remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the Git origin remote.' }
    $repository = ConvertFrom-GitHubOrigin ($origin -join "`n")
    $headers = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'eklee-home-maintenance-setup'; 'X-GitHub-Api-Version' = '2022-11-28' }
    try { $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/releases/latest" -Headers $headers }
    catch {
        try {
            $releaseJson = & gh api "repos/$repository/releases/latest" 2>$null
            if ($LASTEXITCODE -ne 0 -or -not $releaseJson) { throw 'GitHub CLI release request failed.' }
            $release = ($releaseJson -join "`n") | ConvertFrom-Json
        } catch { throw 'Could not retrieve the latest stable GitHub Release. Check that a release exists, connectivity, API rate limits, and GitHub CLI authentication and repository access.' }
    }
    if ($null -eq $release -or @('draft', 'prerelease', 'tag_name' | Where-Object { $_ -notin $release.PSObject.Properties.Name }).Count -gt 0 -or
        $release.draft -ne $false -or $release.prerelease -ne $false -or $release.tag_name -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
        throw 'The latest stable GitHub Release must have a bare MAJOR.MINOR.PATCH tag and must not be a draft or prerelease. Publish a valid stable release and retry.'
    }
    $digest = Get-ContainerImageDigest -Repository $repository -Tag $release.tag_name
    return @{ Version = [string]$release.tag_name; Image = "ghcr.io/$repository@$digest" }
}

function Resolve-ContainerImage {
    param([string]$Path, [string]$ExplicitVersion, [switch]$ReadOnly)
    $origin = & git -C $Path remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the Git origin remote.' }
    $repository = ConvertFrom-GitHubOrigin ($origin -join "`n")
    $tag = Read-ReleaseVersion -Repository $repository -ExplicitVersion $ExplicitVersion
    if ($tag -eq ':build-initial:') {
        if ($ReadOnly) { throw 'Publish an image before selecting a version-only update.' }
        $tag = '0.1'
        $imageTag = "ghcr.io/${repository}:$tag"
        Write-Host "This will build and push $imageTag and may replace an existing tag. Docker must be running and authenticated to GHCR with package write access."
        if ((Read-Host 'Publish this image? (y/N)').Trim() -notmatch '^(?i)y(es)?$') { throw 'Image publication cancelled.' }
        Get-Command docker -ErrorAction Stop | Out-Null
        $revision = (Get-Content -LiteralPath "$Path/Deployment/infra-revision.txt" -Raw).Trim()
        Invoke-SetupCommand docker @('build', '--platform', 'linux/amd64', '--target', 'runtime', '--build-arg', "INFRA_REVISION=$revision", '--build-arg', "APP_VERSION=$tag", '--tag', $imageTag, $Path) | Out-Host
        Invoke-SetupCommand docker @('push', $imageTag) | Out-Host
        while ($true) {
            try {
                $digest = Get-ContainerImageDigest -Repository $repository -Tag $tag
                break
            } catch {
                Write-Warning $_.Exception.Message
                Write-Host "Check that GHCR package $repository is public and the registry is reachable."
                if ((Read-Host 'Retry public image lookup? (y/N)').Trim() -notmatch '^(?i)y(es)?$') { throw 'Public image lookup cancelled. Setup stopped.' }
            }
        }
    } else {
        $digest = Get-ContainerImageDigest -Repository $repository -Tag $tag
    }
    $image = "ghcr.io/$repository@$digest"
    Write-Host "Selected image tag: $tag ($digest)"
    if (-not $ReadOnly) { $null = Invoke-SetupCommand azd @('env', 'set', 'CONTAINER_IMAGE', $image) }
    return $image
}

if ($MyInvocation.InvocationName -ne '.') {
    . "$PSScriptRoot/Setup-Common.ps1"
    $image = Resolve-ContainerImage -Path $RepositoryPath -ExplicitVersion $Version
    Write-Host "CONTAINER_IMAGE set to $image"
}