---
name: commit-and-push
description: "Commit and push reviewed changes with a verified issue reference. Use when asked to commit and push, publish commits, or commit issue work."
---

# Commit And Push

Use [Invoke-CommitAndPush.ps1](./scripts/Invoke-CommitAndPush.ps1) for issue
work. Identify the issue from the task or the issue branch and verify it in the
repository. If no issue can be established, ask the user; do not invent one.
An explicit issue number must agree with the issue branch.

Review the changes, run the relevant checks, and select only the task files.
The script requires an empty index so unrelated staged changes are never
included. It adds `Refs #<issue-number>` and the repository's generated-by
footer to the supplied message. Existing issue commits are not rewritten.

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