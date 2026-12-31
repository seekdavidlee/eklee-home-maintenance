---
name: commit-and-push
description: "Commit and push reviewed issue, release, or Dependabot changes. Use when asked to commit and push, publish commits, or commit issue work."
---

# Commit And Push

Use [Invoke-CommitAndPush.ps1](./scripts/Invoke-CommitAndPush.ps1) to publish
reviewed issue, release, or Dependabot changes.

## Inputs

- `-ExpectedBranch`, `-TaskFiles`, and `-Message`: the intended branch, explicit
    repository-relative paths for the reviewed changes, and the proposed commit
    message. Run the relevant checks before publishing.
- `-IssueNumber`: supply the associated GitHub issue if known and not evident
    from the branch. Ask the user if the script requires an issue you cannot
    identify. Use a standalone `Refs #<issue-number>` line to make the issue
    discoverable by release PR generation. Issue-free releases and Dependabot
    changes can omit `-IssueNumber`.
- `-Dependabot`: use for Dependabot remediation. Put alert links in the commit
    body, not in `-IssueNumber`.

An explicit commit-and-push request authorizes `-CommitAuthorized` and
`-PushAuthorized`. Do not ask again for message approval or push confirmation.
Do not run `Publish` on a commit-only request.

## Example

```powershell
& ./.github/skills/commit-and-push/scripts/Invoke-CommitAndPush.ps1 `
    -Action Publish -ExpectedBranch 'feature/60-example' `
    -TaskFiles @('path/to/file') -Message 'fix: example' `
    -CommitAuthorized -PushAuthorized -Confirm:$false
```

## Outputs

- `Published` includes the commit ID, repository, branch, issue number, files,
  and final message. Report the commit ID and branch to the user.
- `-Action Preview` is optional and read-only. It returns the final message,
  selected files, branch, current HEAD, issue number, and push destination.
- On failure, report the script error. If it says the push outcome is uncertain,
  inspect remote state before retrying.