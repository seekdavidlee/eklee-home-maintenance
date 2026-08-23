[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateLength(4, 11)]
    [ValidatePattern('^[a-z][a-z0-9-]*$')]
    [string]$Prefix,

    [ValidatePattern('^[a-z0-9]+$')]
    [string]$Location = 'eastus',

    [string]$SubscriptionId,

    [string]$EnvironmentName = "${Prefix}-production",

    [ValidatePattern('^https?://')]
    [string]$FrontendRedirectUri,

    [switch]$ConfigureLocalDevelopment
)

$ErrorActionPreference = 'Stop'

function Invoke-AzureCli {
    param([Parameter(Mandatory)][string[]]$Arguments)

    $output = & az @Arguments --only-show-errors
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI command failed: az $($Arguments -join ' ')"
    }

    return $output
}

function Invoke-MicrosoftGraph {
    param(
        [Parameter(Mandatory)][ValidateSet('GET', 'PATCH', 'POST')][string]$Method,
        [Parameter(Mandatory)][string]$Uri,
        [object]$Body
    )

    $arguments = @('rest', '--method', $Method, '--uri', $Uri, '--output', 'json')
    $bodyPath = $null
    if ($null -ne $Body) {
        $bodyPath = Join-Path ([System.IO.Path]::GetTempPath()) "home-maintenance-graph-$([guid]::NewGuid()).json"
        [System.IO.File]::WriteAllText($bodyPath, ($Body | ConvertTo-Json -Depth 20 -Compress), [System.Text.UTF8Encoding]::new($false))
        $arguments += @('--headers', 'Content-Type=application/json', '--body', "@$bodyPath")
    }

    try {
        return (Invoke-AzureCli -Arguments $arguments | ConvertFrom-Json)
    }
    finally {
        if ($bodyPath -and (Test-Path -LiteralPath $bodyPath)) {
            Remove-Item -LiteralPath $bodyPath -Force
        }
    }
}

function Get-ApplicationByDisplayName {
    param([Parameter(Mandatory)][string]$DisplayName)

    $escapedName = $DisplayName.Replace("'", "''")
    $filter = [System.Uri]::EscapeDataString("displayName eq '$escapedName'")
    $result = Invoke-MicrosoftGraph -Method GET -Uri "https://graph.microsoft.com/v1.0/applications?`$filter=$filter"

    if ($result.value.Count -gt 1) {
        throw "More than one Entra application has the display name '$DisplayName'. Rename the duplicates before continuing."
    }

    return $result.value | Select-Object -First 1
}

function Get-OrCreateApplication {
    param(
        [Parameter(Mandatory)][string]$DisplayName,
        [hashtable]$CreateBody
    )

    $application = Get-ApplicationByDisplayName -DisplayName $DisplayName
    if ($null -eq $application) {
        $application = Invoke-MicrosoftGraph -Method POST -Uri 'https://graph.microsoft.com/v1.0/applications' -Body $CreateBody
        Write-Host "Created Entra application '$DisplayName'."
    }
    else {
        Write-Host "Using existing Entra application '$DisplayName'."
    }

    return $application
}

function Set-AzdEnvironmentValue {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Value
    )

    & azd env set $Name $Value
    if ($LASTEXITCODE -ne 0) {
        throw "Azure Developer CLI command failed: azd env set $Name"
    }
}

function Set-LocalDevelopmentConfiguration {
    param(
        [Parameter(Mandatory)][string]$TenantId,
        [Parameter(Mandatory)][string]$ClientId,
        [Parameter(Mandatory)][string]$AllowedUserObjectId,
        [Parameter(Mandatory)][string]$ResourceGroupName
    )

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw 'The .NET SDK is required to configure local development settings.'
    }

    $storageAccounts = @(Invoke-AzureCli -Arguments @(
        'storage', 'account', 'list',
        '--resource-group', $ResourceGroupName,
        '--query', '[].{name:name,blobEndpoint:primaryEndpoints.blob}',
        '--output', 'json'
    ) | ConvertFrom-Json)

    if ($storageAccounts.Count -ne 1) {
        throw "Expected exactly one storage account in resource group '$ResourceGroupName', found $($storageAccounts.Count)."
    }

    $storageUri = $storageAccounts[0].blobEndpoint.TrimEnd('/')
    $apiProject = Join-Path $PSScriptRoot '..\HomeMaintenance.Api\HomeMaintenance.Api.csproj'
    $frontendEnvironmentFile = Join-Path $PSScriptRoot '..\frontend\.env.local'
    $frontendEnvironment = @(
        "VITE_AZURE_AD_CLIENT_ID=$ClientId"
        "VITE_AZURE_AD_AUTHORITY=https://login.microsoftonline.com/$TenantId"
        "VITE_AZURE_AD_API_SCOPE=api://$ClientId/access_as_user"
        "VITE_AZURE_AD_REDIRECT_URI=$localRedirectUri"
        'VITE_API_PROXY_TARGET=http://localhost:5219'
    )

    $apiSecrets = [ordered]@{
        StorageUri = $storageUri
        StorageContainerName = 'maintenance'
        'AzureAd:TenantId' = $TenantId
        'AzureAd:ClientId' = $ClientId
        AllowedUserObjectId = $AllowedUserObjectId
    }

    foreach ($apiSecret in $apiSecrets.GetEnumerator()) {
        & dotnet user-secrets set $apiSecret.Key $apiSecret.Value --project $apiProject
        if ($LASTEXITCODE -ne 0) {
            throw "Could not set the local API user secret '$($apiSecret.Key)'."
        }
    }

    Set-Content -LiteralPath $frontendEnvironmentFile -Value $frontendEnvironment -Encoding utf8NoBOM
    Write-Host "Configured local API user secrets and '$frontendEnvironmentFile'."
}

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI is required. Install it from https://aka.ms/installazurecliwindows.'
}

if (-not (Get-Command azd -ErrorAction SilentlyContinue)) {
    throw 'Azure Developer CLI is required. Install it from https://aka.ms/azure-dev/install.'
}

if ($SubscriptionId) {
    Invoke-AzureCli -Arguments @('account', 'set', '--subscription', $SubscriptionId) | Out-Null
}

$account = Invoke-AzureCli -Arguments @('account', 'show', '--query', '{subscriptionId:id,tenantId:tenantId}', '--output', 'json') | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($account.tenantId)) {
    throw 'No Azure tenant is selected. Run az login and select the intended subscription.'
}

$allowedUserObjectId = Invoke-AzureCli -Arguments @('ad', 'signed-in-user', 'show', '--query', 'id', '--output', 'tsv')
if ([string]::IsNullOrWhiteSpace($allowedUserObjectId)) {
    throw 'Could not find the signed-in Entra user object ID.'
}

$resourceGroupName = "${Prefix}-home-maintenance-app"
$applicationDisplayName = "${Prefix}-home-maintenance"
$localRedirectUri = 'http://localhost:5173'

Invoke-AzureCli -Arguments @('group', 'create', '--name', $resourceGroupName, '--location', $Location, '--output', 'none') | Out-Null
Write-Host "Created or updated resource group '$resourceGroupName'."

$application = Get-OrCreateApplication -DisplayName $applicationDisplayName -CreateBody @{
    displayName = $applicationDisplayName
    signInAudience = 'AzureADMyOrg'
    spa = @{ redirectUris = @($localRedirectUri) }
}

$application = Invoke-MicrosoftGraph -Method GET -Uri "https://graph.microsoft.com/v1.0/applications/$($application.id)"

$existingScope = @($application.api.oauth2PermissionScopes | Where-Object { $_.value -eq 'access_as_user' }) | Select-Object -First 1
$scopeId = if ($null -eq $existingScope) { [guid]::NewGuid().ToString() } else { $existingScope.id }

Invoke-MicrosoftGraph -Method PATCH -Uri "https://graph.microsoft.com/v1.0/applications/$($application.id)" -Body @{
    identifierUris = @("api://$($application.appId)")
    api = @{
        requestedAccessTokenVersion = 2
        oauth2PermissionScopes = @(@{
            adminConsentDescription = 'Allow the application to access Home Maintenance on your behalf.'
            adminConsentDisplayName = 'Access Home Maintenance'
            id = $scopeId
            isEnabled = $true
            type = 'User'
            userConsentDescription = 'Allow the application to access Home Maintenance on your behalf.'
            userConsentDisplayName = 'Access Home Maintenance'
            value = 'access_as_user'
        })
    }
    spa = @{ redirectUris = @($localRedirectUri) }
} | Out-Null

$redirectUris = @($application.spa.redirectUris) + $localRedirectUri
if ($FrontendRedirectUri) {
    $redirectUris += $FrontendRedirectUri.TrimEnd('/')
}

Invoke-MicrosoftGraph -Method PATCH -Uri "https://graph.microsoft.com/v1.0/applications/$($application.id)" -Body @{
    spa = @{ redirectUris = @($redirectUris | Sort-Object -Unique) }
} | Out-Null

$environmentCreated = $false
& azd env select $EnvironmentName *> $null
if ($LASTEXITCODE -ne 0) {
    & azd env new $EnvironmentName --subscription $account.subscriptionId --location $Location --no-prompt
    if ($LASTEXITCODE -ne 0) {
        throw "Azure Developer CLI command failed: azd env new $EnvironmentName"
    }
    $environmentCreated = $true
}

if (-not $environmentCreated) {
    Write-Host "Using azd environment '$EnvironmentName'."
}

$environmentValues = [ordered]@{
    AZURE_RESOURCE_GROUP = $resourceGroupName
    AZURE_LOCATION = $Location
    APP_NAME = $Prefix
    ENTRA_TENANT_ID = $account.tenantId
    ENTRA_CLIENT_ID = $application.appId
    ENTRA_ALLOWED_USER_OBJECT_ID = $allowedUserObjectId.Trim()
}

foreach ($environmentValue in $environmentValues.GetEnumerator()) {
    Set-AzdEnvironmentValue -Name $environmentValue.Key -Value $environmentValue.Value
}

& azd env select $EnvironmentName *> $null
if ($LASTEXITCODE -ne 0) {
    throw "Azure Developer CLI command failed: azd env select $EnvironmentName"
}

& azd provision
if ($LASTEXITCODE -ne 0) {
    throw "Azure Developer CLI command failed: azd provision"
}

if ($ConfigureLocalDevelopment) {
    Set-LocalDevelopmentConfiguration `
        -TenantId $account.tenantId `
        -ClientId $application.appId `
        -AllowedUserObjectId $allowedUserObjectId.Trim() `
        -ResourceGroupName $resourceGroupName
}

Write-Host ''
Write-Host 'Deployment initialization and provisioning completed.'
Write-Host "Resource group: $resourceGroupName"
Write-Host "Entra app registration client ID: $($application.appId)"
Write-Host 'Set the ENTRA_* values printed above as GitHub Actions production-environment variables before publishing an image.'
if (-not $ConfigureLocalDevelopment) {
    Write-Host 'Use -ConfigureLocalDevelopment to configure API user secrets and frontend/.env.local for local development.'
}
if (-not $FrontendRedirectUri) {
    Write-Host 'After the Container App exists, rerun this script with -FrontendRedirectUri <container-app-url> to allow browser sign-in there.'
}