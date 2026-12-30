---
name: commit-and-push
description: "Commit and push reviewed issue, release, or Dependabot changes. Use when asked to commit and push, publish commits, or commit issue work."
---

# Commit And Push

Use [Invoke-CommitAndPush.ps1](./scripts/Invoke-CommitAndPush.ps1) for issue,
release, and Dependabot work. A separate issue is not required for Dependabot
remediation: on the approved `security/*` branch, pass `-Dependabot` and omit
`-IssueNumber` when there is no associated issue. Dependabot alert numbers are
not issue numbers; link to the alerts in the commit body instead.

On `release/*` branches, an issue is also optional. For other work, identify the
issue from the task or the issue branch and verify it in the repository. If a
required issue cannot be established, ask the user; do not invent one. An
explicit issue number must agree with the issue branch and is always verified.

Review the changes, run the relevant checks, and select only the task files.
The script requires an empty index so unrelated staged changes are never
included. It adds `Refs #<issue-number>` when an issue is associated and always
adds the repository's generated-by footer to the supplied message. Issue-free
release and Dependabot commits receive no automatic issue reference. Existing issue commits
are not rewritten.

Run the preview from the repository root, supplying the actual branch, files,
message, and, when needed, the verified issue number:

```powershell
$Preview = & ./.github/skills/commit-and-push/scripts/Invoke-CommitAndPush.ps1 `
    -Action Preview -ExpectedBranch 'feature/60-example' `
    -TaskFiles @('path/to/file') -Message 'fix: example' -IssueNumber 60
$Preview | Format-List
```

Show the complete message, selected files, branch, repository, and checks to the
user. Obtain approval for the commit and for an ordinary push to that named
branch. After approval, pass the exact preview values:

```powershell
& ./.github/skills/commit-and-push/scripts/Invoke-CommitAndPush.ps1 `
    -Action Publish -ExpectedBranch $Preview.Branch -ExpectedHead $Preview.Head `
    -TaskFiles $Preview.TaskFiles -Message 'fix: example' `
    -IssueNumber $Preview.IssueNumber -ApprovedMessage $Preview.Message `
    -CommitAuthorized -PushAuthorized
```

For issue-free work, use the actual `release/*` or `security/*` branch and omit
`-IssueNumber` in the preview. The preview returns `IssueNumber = 0`, which can
be passed unchanged to Publish as shown above. For Dependabot work, pass
`-Dependabot` to both Preview and Publish. All approval and push safeguards still
apply.

The script verifies the committed message before pushing and never force-pushes,
amends, rebases, or pushes tags. If a check fails after the commit, leave it
local and report the failure. A successful new commit does not fix missing
references in earlier commits; PR publication checks still apply to the entire
source-only history.

Run the isolated [commit-and-push tests](../tests/Test-CommitAndPush.ps1) after
changing the workflow:

```powershell
& ./.github/skills/tests/Test-CommitAndPush.ps1
```