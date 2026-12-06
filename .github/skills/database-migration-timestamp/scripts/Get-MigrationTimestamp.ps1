$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$migrationsRoot = Join-Path $repoRoot 'Eklee.HomeMaintenance/database'
$timestamp = [DateTime]::UtcNow.ToString('yyyyMMddHHmmss', [System.Globalization.CultureInfo]::InvariantCulture)

foreach ($directory in Get-ChildItem -LiteralPath $migrationsRoot -Directory) {
    if ([string]::CompareOrdinal($timestamp, $directory.Name) -le 0) {
        throw "Current UTC timestamp $timestamp is not later than migration $($directory.Name). Check the system clock and migration versions."
    }
}

$timestamp