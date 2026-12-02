#Requires -Version 7.4
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$ProfilePath = (Join-Path $HOME '.eklee-home-maintenance/setup-dev.json'),
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
    [string]$GitHubRepository
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Setup-Common.ps1"
$repositoryPath = Split-Path -Parent $PSScriptRoot
$target = Read-SetupProfile -Path $ProfilePath -Purpose maintainer
if ($PSCmdlet.ShouldProcess("$($target.environmentName) / $GitHubRepository", 'Deploy non-production resources and configure GitHub dev OIDC')) {
    Get-Command gh -ErrorAction Stop | Out-Null
    Invoke-SetupDeployment -Target $target -RepositoryPath $repositoryPath
    Push-Location $repositoryPath
    try {
        Set-MaintainerIdentity -Target $target -Repository $GitHubRepository
    }
    finally { Pop-Location }
}