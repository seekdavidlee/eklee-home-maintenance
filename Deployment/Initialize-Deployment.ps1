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
    [string]$FrontendRedirectUri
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
    if ($null -ne $Body) {
        $arguments += @('--headers', 'Content-Type=application/json', '--body', ($Body | ConvertTo-Json -Depth 20 -Compress))
    }

    $output = Invoke-AzureCli -Arguments $arguments
    return ($output | ConvertFrom-Json)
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

    $output = & azd env set $Name $Value
    if ($LASTEXITCODE -ne 0) {
        throw "Azure Developer CLI command failed: azd env set $Name"
    }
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
$apiDisplayName = "${Prefix}-home-maintenance-api"
$frontendDisplayName = "${Prefix}-home-maintenance-spa"
$localRedirectUri = 'http://localhost:5173'

Invoke-AzureCli -Arguments @('group', 'create', '--name', $resourceGroupName, '--location', $Location, '--output', 'none') | Out-Null
Write-Host "Created or updated resource group '$resourceGroupName'."

$apiApplication = Get-OrCreateApplication -DisplayName $apiDisplayName -CreateBody @{
    displayName = $apiDisplayName
    signInAudience = 'AzureADMyOrg'
}

$frontendApplication = Get-OrCreateApplication -DisplayName $frontendDisplayName -CreateBody @{
    displayName = $frontendDisplayName
    signInAudience = 'AzureADMyOrg'
    spa = @{ redirectUris = @($localRedirectUri) }
}

$apiApplication = Invoke-MicrosoftGraph -Method GET -Uri "https://graph.microsoft.com/v1.0/applications/$($apiApplication.id)"
$frontendApplication = Invoke-MicrosoftGraph -Method GET -Uri "https://graph.microsoft.com/v1.0/applications/$($frontendApplication.id)"

$existingScope = @($apiApplication.api.oauth2PermissionScopes | Where-Object { $_.value -eq 'access_as_user' }) | Select-Object -First 1
$scopeId = if ($null -eq $existingScope) { [guid]::NewGuid().ToString() } else { $existingScope.id }

Invoke-MicrosoftGraph -Method PATCH -Uri "https://graph.microsoft.com/v1.0/applications/$($apiApplication.id)" -Body @{
    identifierUris = @("api://$($apiApplication.appId)")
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
        preAuthorizedApplications = @(@{
            appId = $frontendApplication.appId
            delegatedPermissionIds = @($scopeId)
        })
    }
} | Out-Null

$redirectUris = @($frontendApplication.spa.redirectUris) + $localRedirectUri
if ($FrontendRedirectUri) {
    $redirectUris += $FrontendRedirectUri.TrimEnd('/')
}

Invoke-MicrosoftGraph -Method PATCH -Uri "https://graph.microsoft.com/v1.0/applications/$($frontendApplication.id)" -Body @{
    spa = @{ redirectUris = @($redirectUris | Sort-Object -Unique) }
    requiredResourceAccess = @(@{
        resourceAppId = $apiApplication.appId
        resourceAccess = @(@{
            id = $scopeId
            type = 'Scope'
        })
    })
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
    ENTRA_API_CLIENT_ID = $apiApplication.appId
    ENTRA_FRONTEND_CLIENT_ID = $frontendApplication.appId
    ENTRA_ALLOWED_USER_OBJECT_ID = $allowedUserObjectId.Trim()
}

foreach ($environmentValue in $environmentValues.GetEnumerator()) {
    Set-AzdEnvironmentValue -Name $environmentValue.Key -Value $environmentValue.Value
}

Write-Host ''
Write-Host 'Deployment initialization completed.'
Write-Host "Resource group: $resourceGroupName"
Write-Host "API app registration client ID: $($apiApplication.appId)"
Write-Host "SPA app registration client ID: $($frontendApplication.appId)"
Write-Host 'Set the ENTRA_* values printed above as GitHub Actions production-environment variables before publishing an image.'
if (-not $FrontendRedirectUri) {
    Write-Host 'After the Container App exists, rerun this script with -FrontendRedirectUri <container-app-url> to allow browser sign-in there.'
}