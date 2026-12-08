#Requires -Version 7.4
[CmdletBinding()]
param([switch]$RequireSchedulerSuccess)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Setup-Common.ps1"
$environment = Get-SetupEnvironment
$account = Invoke-AzureJson @('account', 'show')
if ($environment['SETUP_PURPOSE'] -notin @('consumer', 'maintainer') -or $account.id -ne $environment['AZURE_SUBSCRIPTION_ID'] -or
    $account.tenantId -ne $environment['AZURE_TENANT_ID']) { throw 'Select the azd environment and the matching Azure CLI account.' }
$group = $environment['RESOURCE_GROUP']
$maintainer = $environment['SETUP_PURPOSE'] -eq 'maintainer'
$enabled = $maintainer -or $environment['ENABLE_EMAIL_REMINDERS'] -ceq 'true'
$cadence = Get-ReminderCadence $environment['REMINDER_CADENCE_HOURS']
$expectedCron = Get-ReminderCron $cadence
if (-not $enabled -and $RequireSchedulerSuccess) { throw 'Scheduler execution is not expected while reminders are disabled.' }
$slots = @('')
if ($maintainer) { $slots += @('RELEASE_', 'BRANCH_') }
$jobs = @(Invoke-AzureJson @('containerapp', 'job', 'list', '--resource-group', $group))
$schedulerIds = [System.Collections.Generic.HashSet[guid]]::new()
foreach ($slot in $slots) {
    $appName = $environment["${slot}CONTAINER_APP_NAME"]
    $app = Invoke-AzureJson @('containerapp', 'show', '--name', $appName, '--resource-group', $group)
    $container = @($app.properties.template.containers | Where-Object { $_.name -ceq 'home-maintenance' })
    if ($container.Count -ne 1) { throw "Expected one home-maintenance container for $appName." }
    $settings = @{}
    foreach ($variable in $container[0].env) { $settings[$variable.name] = $variable }
    $fqdn = $app.properties.configuration.ingress.fqdn
    if ($fqdn -notmatch '^[a-z0-9.-]+\.azurecontainerapps\.io$') { throw "Expected an Azure Container Apps hostname for $appName." }
    $health = Invoke-WebRequest -Uri "https://$fqdn/api/health" -TimeoutSec 30
    if ($health.StatusCode -ne 200) { throw "$appName is not ready." }
    if (-not $enabled) {
        $jobName = "$($environment['RESOURCE_PREFIX'])-reminder-scheduler"
        if (@($jobs | Where-Object { $_.name -ceq $jobName }).Count -ne 0 -or
            ($settings.ContainsKey('EmailReminders__Enabled') -and $settings['EmailReminders__Enabled'].value -ceq 'true')) {
            throw "Reminders were not disabled for $appName."
        }
        Write-Output "${appName}: ready with email reminders disabled and no scheduler."
        continue
    }
    $jobName = $environment["${slot}REMINDER_JOB_NAME"]
    $schedulerId = [guid]$environment["${slot}REMINDER_SCHEDULER_OBJECT_ID"]
    if (-not $jobName -or $schedulerId -eq [guid]::Empty -or -not $schedulerIds.Add($schedulerId)) {
        throw "Expected a job name and distinct scheduler identity for $appName."
    }
    $job = @($jobs | Where-Object { $_.name -ceq $jobName })
    if ($job.Count -ne 1) { throw "Expected one scheduler named $jobName for $appName." }
    $scheduler = @($job[0].properties.template.containers | Where-Object { $_.name -ceq 'scheduler' })
    if ($scheduler.Count -ne 1 -or $scheduler[0].image -cne $container[0].image) {
        throw "Scheduler $jobName must use the same image as $appName. Update the scheduler image and retry."
    }
    $jobHost = @($job[0].properties.template.containers.env | Where-Object { $_.name -ceq 'SCHEDULER_API_HOST' })
    if ($jobHost.Count -ne 1 -or $jobHost[0].value -cne $fqdn -or
        $job[0].properties.configuration.triggerType -cne 'Schedule' -or
        $job[0].properties.configuration.scheduleTriggerConfig.cronExpression -cne $expectedCron -or
        $settings['EmailReminders__Enabled'].value -cne 'true' -or
        $settings['EmailReminders__EncryptionKey'].secretRef -cne 'reminder-encryption-key' -or
        $settings['EmailReminders__SchedulerObjectId'].value -ne $schedulerId.ToString()) {
        throw "The deployed reminder settings or scheduler cadence do not match $appName."
    }
    if ($RequireSchedulerSuccess) {
        $runs = @(Invoke-AzureJson @('containerapp', 'job', 'execution', 'list', '--name', $jobName, '--resource-group', $group))
        $latest = $runs | Sort-Object { $_.properties.startTime } -Descending | Select-Object -First 1
        if ($latest.properties.status -cne 'Succeeded') { throw "The latest scheduler execution did not succeed for $appName." }
    }
    Write-Output "${appName}: ready with email reminders enabled and a $cadence-hour scheduler ($expectedCron UTC)."
}