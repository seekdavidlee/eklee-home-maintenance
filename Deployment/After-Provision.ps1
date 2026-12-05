#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Setup-Common.ps1"
$environment = Get-SetupEnvironment
if ($environment['SETUP_PURPOSE'] -eq 'maintainer' -or $environment['ENABLE_EMAIL_REMINDERS'] -ceq 'true') {
	Grant-ReminderSchedulerRole -Environment $environment
}
$appUrl = [uri]$environment.APP_URL
if ($appUrl.Scheme -ne 'https' -or $appUrl.AbsolutePath -ne '/' -or $appUrl.UserInfo -or $appUrl.Query -or $appUrl.Fragment) { throw 'Invalid application URL from provisioning.' }
$targets = @(@{ name = $environment.CONTAINER_APP_NAME; url = $environment.APP_URL; domain = $environment['CUSTOM_DOMAIN_NAME'] })
if ($environment.SETUP_PURPOSE -eq 'maintainer') {
	$targets += @(
		@{ name = $environment.RELEASE_CONTAINER_APP_NAME; url = $environment.RELEASE_APP_URL; domain = $environment['CUSTOM_RELEASE_DOMAIN_NAME'] },
		@{ name = $environment.BRANCH_CONTAINER_APP_NAME; url = $environment.BRANCH_APP_URL; domain = $environment['CUSTOM_BRANCH_DOMAIN_NAME'] }
	)
}
foreach ($target in $targets) {
$customDomain = ConvertTo-SetupCustomDomain $target.domain
if ($customDomain) {
	$arguments = @('--name', $target.name, '--resource-group', $environment.RESOURCE_GROUP, '--subscription', $environment.AZURE_SUBSCRIPTION_ID)
	$app = Invoke-AzureJson (@('containerapp', 'show') + $arguments)
	$domains = @($app.properties.configuration.ingress['customDomains'] | Where-Object { $null -ne $_ -and $_.name -eq $customDomain })
	if ($domains.Count -eq 0 -or $domains[0].bindingType -ne 'SniEnabled') {
		$verificationId = [string]$app.properties['customDomainVerificationId']
		$fqdn = [string]$app.properties.configuration.ingress['fqdn']
		if ([string]::IsNullOrWhiteSpace($verificationId) -or [string]::IsNullOrWhiteSpace($fqdn)) { throw 'Azure did not return the DNS verification ID or Container App hostname.' }
		Write-Host "Create or update these public DNS records for $customDomain`:"
		Write-Host "  TXT   asuid.$customDomain  $verificationId"
		Write-Host "  CNAME $customDomain  $fqdn"
		if ($env:CI -eq 'true' -or [Console]::IsInputRedirected) { throw 'DNS confirmation requires an interactive terminal. Configure the records and rerun setup interactively.' }
		$null = Read-Host 'After updating DNS and allowing it to propagate, press Enter to continue'
	}
	if ($domains.Count -eq 0) {
		$null = Invoke-SetupCommand az (@('containerapp', 'hostname', 'add') + $arguments + @('--hostname', $customDomain, '--output', 'none'))
	}
	if ($domains.Count -eq 0 -or $domains[0].bindingType -ne 'SniEnabled') {
		$environmentName = "$($environment.RESOURCE_PREFIX)-environment"
		$bindArguments = @('containerapp', 'hostname', 'bind') + $arguments + @('--hostname', $customDomain, '--environment', $environmentName, '--validation-method', 'CNAME', '--output', 'none')
		$bindError = $null
		$deadline = [DateTime]::UtcNow.AddMinutes(20)
		$certificateArguments = @('containerapp', 'env', 'certificate', 'list', '--name', $environmentName, '--resource-group', $environment.RESOURCE_GROUP, '--subscription', $environment.AZURE_SUBSCRIPTION_ID)
		while ($true) {
			$certificates = @(Invoke-AzureJson $certificateArguments | Where-Object {
				$_['type'] -eq 'Microsoft.App/managedEnvironments/managedCertificates' -and $_.properties['subjectName'] -eq $customDomain
			})
			$ready = @($certificates | Where-Object { $_.properties['provisioningState'] -eq 'Succeeded' } | Sort-Object { $_.id })
			if ($ready.Count -gt 0) {
				$null = Invoke-SetupCommand az ($bindArguments + @('--certificate', $ready[0].id))
				break
			}
			$pending = @($certificates | Where-Object { $_.properties['provisioningState'] -eq 'Pending' })
			if ($pending.Count -gt 0) {
				if ([DateTime]::UtcNow -ge $deadline) { throw "Managed certificate for '$customDomain' is still pending after 20 minutes. Check Azure and rerun Deployment/After-Provision.ps1; do not create another request." }
				Write-Host "Waiting for existing managed certificate for '$customDomain' (state: Pending)..."
				Start-Sleep -Seconds 30
				continue
			}
			if ($certificates.Count -gt 0) {
				$states = ($certificates | ForEach-Object { $_.properties['provisioningState'] } | Sort-Object -Unique) -join ', '
				throw "Managed certificate for '$customDomain' is in state '$states'. Check Azure certificate provisioning and rerun setup."
			}
			if ($null -ne $bindError) { throw $bindError }
			try {
				$null = Invoke-SetupCommand az $bindArguments
				break
			} catch { $bindError = $_ }
		}
	}
}
}
$spa = Invoke-AzureJson @('ad', 'app', 'show', '--id', $environment.SPA_CLIENT_ID)
$spaSettings = $spa.spa
foreach ($target in $targets) {
	$targetUrl = [uri]$target.url
	if ($targetUrl.Scheme -ne 'https' -or $targetUrl.AbsolutePath -ne '/' -or $targetUrl.UserInfo -or $targetUrl.Query -or $targetUrl.Fragment) { throw 'Invalid application URL from provisioning.' }
	$spaSettings.redirectUris = @(@($spaSettings.redirectUris) + $targetUrl.GetLeftPart([UriPartial]::Authority) | Select-Object -Unique)
	$customDomain = ConvertTo-SetupCustomDomain $target.domain
	if ($customDomain) { $spaSettings.redirectUris = @(@($spaSettings.redirectUris) + "https://$customDomain" | Select-Object -Unique) }
}
Invoke-SetupGraph PATCH "https://graph.microsoft.com/v1.0/applications/$($spa.id)" @{ spa = $spaSettings }
foreach ($target in $targets) {
	Assert-SingleSetupRevision -ContainerAppName $target.name -ResourceGroupName $environment.RESOURCE_GROUP -SubscriptionId $environment.AZURE_SUBSCRIPTION_ID
}