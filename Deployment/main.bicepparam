using './main.bicep'

param location = readEnvironmentVariable('AZURE_LOCATION')
param appName = readEnvironmentVariable('APP_NAME', 'home-maintenance')
param storageAccountName = readEnvironmentVariable('STORAGE_ACCOUNT_NAME', '')
param containerImage = readEnvironmentVariable('CONTAINER_IMAGE', '')
param tenantId = readEnvironmentVariable('ENTRA_TENANT_ID')
param apiClientId = readEnvironmentVariable('ENTRA_API_CLIENT_ID')
param frontendClientId = readEnvironmentVariable('ENTRA_FRONTEND_CLIENT_ID')
param allowedUserObjectId = readEnvironmentVariable('ENTRA_ALLOWED_USER_OBJECT_ID')
