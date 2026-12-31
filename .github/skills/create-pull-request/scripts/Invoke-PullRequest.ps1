#!/usr/bin/env pwsh
#Requires -Version 7.4

<#
.SYNOPSIS
    Resolves release-aware routing, previews, creates, or reuses one verified PR.
.DESCRIPTION
    Resolve only fetches and resolves routing. Preview and Create require
    published content, check all open PRs for the source, and reject
    ambiguous or differently targeted PRs. No action commits or pushes.
.PARAMETER Action
    Resolve (default), Preview, or Create. Create supports WhatIf and Confirm.
.PARAMETER Base
    Optional explicit origin branch; otherwise release-aware routing applies.
.PARAMETER Title
    Approved PR title; required for Preview and Create.
.PARAMETER BodyFile
    Non-empty Markdown body; required for Preview and Create. Omit the
    Issues Closed On Merge section and closing references for release PRs.
.PARAMETER ExpectedFingerprint
     Fingerprint of the published snapshot and final PR text returned by Preview;
     required for Create.
.PARAMETER TaskFiles
    Optional working-file selection, kept consistent across Preview and Create.
.PARAMETER IssueNumber
    Issue associated with every non-merge source commit. Inferred from issue
    branches when omitted; an explicit value must match the branch issue.
.PARAMETER RequestCopilotReview
    Request Balanced Copilot review after creating or verifying a reused PR.
.PARAMETER RepoRoot
    Repository checkout; defaults to this script's repository.
.OUTPUTS
    Resolved, BaseSelectionRequired, PullRequestSelectionRequired, Preview,
    Created, or Reused, with the verified branch pair and published PR identity.
.EXAMPLE
    ./Invoke-PullRequest.ps1 -Action Resolve
.EXAMPLE
    ./Invoke-PullRequest.ps1 -Action Preview -Base release/1.2.0 `
        -Title 'Fix validation' -BodyFile ./pr.md
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [ValidateSet('Resolve', 'Preview', 'Create')][string]$Action = 'Resolve',
    [string]$Base,
    [string]$Title,
    [string]$BodyFile,
    [Alias('ReviewedFingerprint')][string]$ExpectedFingerprint,
    [string[]]$TaskFiles,
    [ValidateRange(1, [int]::MaxValue)][int]$IssueNumber,
    [switch]$RequestCopilotReview,
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../_shared/RepositoryTools.ps1')

function Get-SourcePullRequests {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Context)

    $Head = [uri]::EscapeDataString("$($Context.Repository.Split('/')[0]):$($Context.Source)")
    $Pages = Invoke-SkillJson @(
        'api', '--method', 'GET', '--paginate', '--slurp',
        "repos/$($Context.Repository)/pulls?state=open&head=$Head&per_page=100"
    )
    return @($Pages | ForEach-Object { $_ | ForEach-Object { $_ } })
}

function Assert-ReleaseApplicationVersion {
    param([string]$Source, [string]$Base, [string]$Commit)

    if (-not $Source.StartsWith('release/') -or $Base -cne 'main') { return }
    $Version = $Source.Substring(8)
    if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
        throw "Release branch '$Source' must contain a bare MAJOR.MINOR.PATCH version."
    }
    try {
        $Package = (Invoke-SkillCommand git @('show', "${Commit}:Eklee.HomeMaintenance.UI/package.json")) | ConvertFrom-Json -AsHashtable
        $Lock = (Invoke-SkillCommand git @('show', "${Commit}:Eklee.HomeMaintenance.UI/package-lock.json")) | ConvertFrom-Json -AsHashtable
    }
    catch { throw "Cannot read committed application version metadata at ${Commit}: $($_.Exception.Message)" }
    if ($Package -isnot [System.Collections.IDictionary] -or $Lock -isnot [System.Collections.IDictionary] -or
        $Lock.packages -isnot [System.Collections.IDictionary] -or
        $Package.version -cne $Version -or $Lock.version -cne $Version -or
        $Lock.packages[''].version -cne $Version) {
        throw "Release '$Source' requires application package and lockfile versions to match '$Version' at $Commit. Update, commit, and publish the version metadata before retrying."
    }
}

function Assert-ReleaseDefaultBranch {
    param([string]$Repository, [string]$Source, [string]$Base)

    if ($Source -cnotlike 'release/*' -or $Base -cne 'main') { return }
    $RepositoryInfo = Invoke-SkillJson @('repo', 'view', $Repository, '--json', 'defaultBranchRef')
    if ($RepositoryInfo.defaultBranchRef.name -cne $Base) {
        throw "Release PR base '$Base' is not the GitHub default branch. Merging this PR would not close linked issues."
    }
}

function Get-ReleaseClosingIssues {
    param([string]$Repository, [string]$Source, [string]$Head)

    $Numbers = [System.Collections.Generic.HashSet[int]]::new()
    $ReferencePattern = '(?m)^Refs #([1-9][0-9]*)[ \t]*\r?$'
    $Commits = (Invoke-SkillCommand git @('rev-list', "refs/remotes/origin/main..$Head")) -split "`n"
    foreach ($Commit in $Commits | Where-Object { $_ }) {
        $Message = Invoke-SkillCommand git @('show', '-s', '--format=%B', $Commit)
        $CommitReferences = [regex]::Matches($Message, $ReferencePattern)
        $Pages = Invoke-SkillJson @(
            'api', '--method', 'GET', '--paginate', '--slurp', "repos/$Repository/commits/$Commit/pulls?per_page=100"
        )
        $Merged = @($Pages | ForEach-Object { $_ | ForEach-Object { $_ } } | Where-Object {
            $_.merged_at -and $_.base.ref -ceq $Source -and $_.base.repo.full_name -ieq $Repository
        })
        if ($Merged.Count -eq 0 -and $CommitReferences.Count -eq 0) { continue }
        if ($Merged.Count -ne 1) {
            throw "Commit $Commit has no unique associated PR merged into '$Source'. Verify the association before retrying."
        }
        $References = [regex]::Matches([string]$Merged[0].body, $ReferencePattern)
        if ($References.Count -eq 0) { $References = $CommitReferences }
        foreach ($Reference in $References) { $null = $Numbers.Add([int]$Reference.Groups[1].Value) }
    }
    foreach ($Number in $Numbers | Sort-Object) {
        $Issue = Invoke-SkillJson @('api', '--method', 'GET', "repos/$Repository/issues/$Number")
        if ($Issue.number -ne $Number -or $Issue.Contains('pull_request')) {
            throw "Release reference #$Number is not an issue in '$Repository'."
        }
        $Number
    }
}

function Format-ReleasePullRequestBody {
    param([string]$Body, [int[]]$ClosingIssues)

    if ($Body -match '(?im)^\s*#{1,6}\s+Issues Closed On Merge\s*#*\s*$' -or
        $Body -match '(?i)\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)(?:\s*:\s*|\s+)(?:(?:[\w.-]+/[\w.-]+)?#\d+|https?://)') {
        throw 'Omit the Issues Closed On Merge section and closing references from the input body; the script generates them.'
    }
    $Links = 'None'
    if ($ClosingIssues.Count -gt 0) { $Links = ($ClosingIssues | ForEach-Object { "Closes #$_" }) -join "`n" }
    return "## Issues Closed On Merge`n`n$Links`n`n$($Body.TrimEnd())"
}

if ($MyInvocation.InvocationName -ne '.') {
    Push-Location $RepoRoot
    try {
        $Context = Get-SkillContext
        $Routing = Get-SkillRouting -Source $Context.Source -Repository $Context.Repository -Base $Base
        if ($Routing.Status -eq 'BaseSelectionRequired') { return $Routing }
        if ($Action -eq 'Resolve') {
            return [pscustomobject]@{ Status = 'Resolved'; Context = $Context; Routing = $Routing }
        }
        $Body = if ($BodyFile -and (Test-Path -LiteralPath $BodyFile -PathType Leaf)) {
            Get-Content -LiteralPath $BodyFile -Raw
        }
        if ([string]::IsNullOrWhiteSpace($Title) -or [string]::IsNullOrWhiteSpace($Body)) {
            throw 'Preview/Create require a title and non-empty body file.'
        }
        if ($Action -eq 'Create' -and [string]::IsNullOrWhiteSpace($ExpectedFingerprint)) {
            throw 'Create requires the snapshot fingerprint returned by Preview.'
        }
        $Snapshot = Get-SkillSnapshot -Context $Context -Base $Routing.Base -TaskFiles $TaskFiles
        if ($Snapshot.WorkingFiles.Count -gt 0) {
            throw 'Task files have unpublished working changes. Obtain commit and push approval separately.'
        }
        $Published = (Invoke-SkillCommand git @(
            'rev-parse', "refs/remotes/origin/$($Context.Source)"
        )).Trim()
        if ($Context.Head -cne $Published) {
            throw 'Local HEAD is not the published source tip. Obtain named-branch push approval separately.'
        }
        Assert-ReleaseApplicationVersion -Source $Context.Source -Base $Routing.Base -Commit $Published
        Assert-ReleaseDefaultBranch -Repository $Context.Repository -Source $Context.Source -Base $Routing.Base
        $ClosingIssues = @()
        $IsReleasePullRequest = $Context.Source -clike 'release/*' -and $Routing.Base -ceq 'main'
        if ($IsReleasePullRequest) {
            $ClosingIssues = @(Get-ReleaseClosingIssues -Repository $Context.Repository -Source $Context.Source -Head $Published)
            $Body = Format-ReleasePullRequestBody -Body $Body -ClosingIssues $ClosingIssues
        }
        $PreviewContent = ConvertTo-Json -Compress -InputObject @($Snapshot.Fingerprint, $Published, $Title, $Body)
        $Fingerprint = [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData(
            [System.Text.Encoding]::UTF8.GetBytes($PreviewContent)
        ))
        if ($ExpectedFingerprint -and $Fingerprint -cne $ExpectedFingerprint) {
            throw 'Content or base changed since Preview. Preview the updated PR before retrying.'
        }
        $ResolvedIssue = Get-SkillCommitIssue -Source $Context.Source -IssueNumber $IssueNumber
        if ($ResolvedIssue) {
            $Commits = @((Invoke-SkillCommand git @(
                'rev-list', '--no-merges', "refs/remotes/origin/$($Routing.Base)..HEAD"
            )) -split "`n" | Where-Object { $_ })
            foreach ($CommitSha in $Commits) {
                $CommitMessage = Invoke-SkillCommand git @('show', '-s', '--format=%B', $CommitSha)
                try { Assert-SkillCommitIssueReference -Message $CommitMessage -IssueNumber $ResolvedIssue }
                catch { throw "Commit ${CommitSha}: $($_.Exception.Message) Stop; do not rewrite history without approval." }
            }
        }
        $Matches = @(Get-SourcePullRequests -Context $Context)
        if ($Matches.Count -gt 1 -or
            ($Matches.Count -eq 1 -and $Matches[0].base.ref -cne $Routing.Base)) {
            return [pscustomobject]@{
                Status = 'PullRequestSelectionRequired'; Context = $Context
                Routing = $Routing; PullRequests = $Matches
            }
        }
        $Status = 'Preview'
        $PullRequest = $null
        $CreateOperation = "Create PR $($Context.Source) -> $($Routing.Base)"
        if ($RequestCopilotReview) { $CreateOperation += ' and request Balanced Copilot code review' }
        if ($Matches.Count -eq 1) {
            $PullRequest = Get-SkillPullRequest $Context.Repository $Matches[0].number
            Assert-SkillPullRequest $PullRequest $Context.Repository $Context.Source $Routing.Base $Published
            if ($PullRequest.title -cne $Title -or
                $PullRequest.body -cne $Body) {
                throw 'Existing PR title/body differ from approved content. Obtain approval before updating or reusing its description.'
            }
            if ($Action -eq 'Create') { $Status = 'Reused' }
        }
        elseif ($Action -eq 'Create' -and
            $PSCmdlet.ShouldProcess($Context.Repository, $CreateOperation)) {
            $Created = Invoke-SkillCommand gh @(
                'pr', 'create', '--repo', $Context.Repository, '--head', $Context.Source,
                '--base', $Routing.Base, '--title', $Title, '--body', $Body
            )
            $Url = ($Created -split "`n" | Select-Object -Last 1).Trim()
            $Prefix = [regex]::Escape("$($Context.RepositoryUrl)/pull/")
            if ($Url -notmatch "^$Prefix(?<number>\d+)$") {
                throw 'Uncertain creation result. Run Preview to inspect server state before retrying.'
            }
            $PullRequest = Get-SkillPullRequest $Context.Repository ([int]$Matches['number'])
            Assert-SkillPullRequest $PullRequest $Context.Repository $Context.Source $Routing.Base $Published
            if ($IsReleasePullRequest -and $PullRequest.body -cne $Body) {
                throw 'Created release PR body differs from Preview. Inspect the live PR before retrying; no review was requested.'
            }
            $Status = 'Created'
        }
        $CopilotReview = $null
        if ($RequestCopilotReview -and
            ($Status -eq 'Created' -or ($Status -eq 'Reused' -and
                $PSCmdlet.ShouldProcess($PullRequest.html_url, 'Request Balanced Copilot code review')))) {
            try {
                $ReviewScript = Join-Path $PSScriptRoot '../../request-github-code-review/scripts/Request-CopilotReview.ps1'
                $CopilotReview = & $ReviewScript -Repository $Context.Repository -Number $PullRequest.number `
                    -Source $Context.Source -Base $Routing.Base -Head $Published -RepoRoot (Get-Location).Path -Confirm:$false
            }
            catch {
                $CopilotReview = [pscustomobject]@{ Status = 'Blocked'; Error = $_.Exception.Message }
            }
        }
        return [pscustomobject]@{
            Status = $Status; Repository = $Context.Repository; Source = $Context.Source
            Base = $Routing.Base; Head = $Published; Routing = $Routing
            Title = $Title; Body = $Body; ClosingIssues = $ClosingIssues
            PullRequest = $PullRequest; Fingerprint = $Fingerprint
            IssueNumber = $ResolvedIssue; CopilotReview = $CopilotReview
        }
    }
    finally {
        Pop-Location
    }
}