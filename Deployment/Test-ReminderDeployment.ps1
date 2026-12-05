#Requires -Version 7.4
[CmdletBinding()]
param([switch]$RequireSchedulerSuccess)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Setup-Common.ps1"
$environment = Get-SetupEnvironment
$account = Invoke-AzureJson @('account', 'show')
if ($environment['SETUP_PURPOSE'] -cne 'consumer' -or $account.id -ne $environment['AZURE_SUBSCRIPTION_ID'] -or
    $account.tenantId -ne $environment['AZURE_TENANT_ID']) { throw 'Select the consumer azd environment and the matching Azure CLI account.' }
$group = $environment['RESOURCE_GROUP']
$appName = $environment['CONTAINER_APP_NAME']
$app = Invoke-AzureJson @('containerapp', 'show', '--name', $appName, '--resource-group', $group)
$container = @($app.properties.template.containers | Where-Object { $_.name -ceq 'home-maintenance' })
if ($container.Count -ne 1) { throw 'Expected one home-maintenance container.' }
$enabled = $environment['ENABLE_EMAIL_REMINDERS'] -ceq 'true'
$settings = @{}
foreach ($variable in $container[0].env) { $settings[$variable.name] = $variable }
$jobName = "$($environment['RESOURCE_PREFIX'])-reminder-scheduler"
$jobs = @(Invoke-AzureJson @('containerapp', 'job', 'list', '--resource-group', $group) | Where-Object { $_.name -ceq $jobName })
$fqdn = $app.properties.configuration.ingress.fqdn
if ($fqdn -notmatch '^[a-z0-9.-]+\.azurecontainerapps\.io$') { throw 'Expected an Azure Container Apps hostname.' }
$health = Invoke-WebRequest -Uri "https://$fqdn/api/health" -TimeoutSec 30
if ($health.StatusCode -ne 200) { throw 'The application is not ready.' }
if (-not $enabled) {
    if ($RequireSchedulerSuccess) { throw 'Scheduler execution is not expected while reminders are disabled.' }
    if ($jobs.Count -ne 0 -or $settings['EmailReminders__Enabled'].value -ceq 'true') { throw 'Reminders were not disabled.' }
    Write-Output 'Ready with email reminders disabled and no scheduler.'
    return
}
if ($jobs.Count -ne 1 -or $jobs[0].properties.configuration.triggerType -cne 'Schedule' -or
    $jobs[0].properties.configuration.scheduleTriggerConfig.cronExpression -cne '0 * * * *' -or
    $settings['EmailReminders__Enabled'].value -cne 'true' -or
    $settings['EmailReminders__EncryptionKey'].secretRef -cne 'reminder-encryption-key' -or
    $settings['EmailReminders__SchedulerObjectId'].value -ne $environment['REMINDER_SCHEDULER_OBJECT_ID']) {
    throw 'The deployed reminder settings or hourly scheduler do not match the selected feature mode.'
}
if ($RequireSchedulerSuccess) {
    $runs = @(Invoke-AzureJson @('containerapp', 'job', 'execution', 'list', '--name', $jobName, '--resource-group', $group))
    $latest = $runs | Sort-Object { $_.properties.startTime } -Descending | Select-Object -First 1
    if ($latest.properties.status -cne 'Succeeded') { throw 'The latest scheduler execution did not succeed.' }
}
Write-Output 'Ready with email reminders enabled and an hourly scheduler.'