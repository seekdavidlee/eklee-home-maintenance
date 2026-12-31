---
name: create-pull-request
description: "Create a release-aware GitHub PR and request Balanced Copilot code review. Use when creating pull requests or resolving their base: feature branches target the active release; release branches target main."
---

Use [Invoke-PullRequest.ps1](./scripts/Invoke-PullRequest.ps1) to create or reuse
a PR and request Balanced Copilot review. Local code review is not a
prerequisite for PR creation.

## Inputs

- `-Action`: `Resolve` (default), `Preview`, or `Create`. Resolve, Preview,
  and `-WhatIf` perform no GitHub writes.
- `-Base`: optional remote branch. Use the verified base from the issue handoff
  when available. `-RepoRoot` optionally selects the checkout.
- `-Title`, `-BodyFile`: required for Preview and Create. Summarize the changes,
  issue linkage, actual validation, and limitations. For release PRs, leave out
  closing links and the `Issues Closed On Merge` section; the script adds them.
- `-IssueNumber`: supply the verified issue number when available. `-TaskFiles`
  is an optional working-file selection; keep it consistent across calls.
- `-ExpectedFingerprint`: use Preview's `Fingerprint` for Create.
- `-RequestCopilotReview`: include on Create unless the user opts out.

## Example

Run from the repository root after the branch has been published. Use
`-Action Resolve` first when the target is unknown. Commit and push are separate
from this skill. Get one approval for the final Preview and review kickoff
before running Create.

```powershell
$Script = './.github/skills/create-pull-request/scripts/Invoke-PullRequest.ps1'
$Arguments = @{ Base = 'release/1.2.0'; Title = 'Fix validation'; BodyFile = $PrBodyPath; IssueNumber = 60 }
$Preview = & $Script @Arguments -Action Preview

# After approval of the preview and review kickoff:
& $Script @Arguments -Action Create -ExpectedFingerprint $Preview.Fingerprint -RequestCopilotReview -Confirm:$false
```

## Outputs

- `Resolved`: repository context and routing.
- `Preview`: branch pair, final title and body, `ClosingIssues`, and `Fingerprint`.
- `Created` or `Reused`: report `PullRequest.html_url` and `CopilotReview.Status`
  separately. Use the [review skill](../request-github-code-review/SKILL.md) for
  a review-only retry.
- `BaseSelectionRequired` or `PullRequestSelectionRequired`: report the choices
  and ask the user to select. For errors, report the script's diagnostic.