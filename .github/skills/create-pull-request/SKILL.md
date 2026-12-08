---
name: create-pull-request
description: "Create a release-aware GitHub PR. Use when creating pull requests or resolving their base: feature branches target the active release; release branches target main."
---

## Goal

Create or reuse one PR using
[Invoke-PullRequest.ps1](scripts/Invoke-PullRequest.ps1).

## Inputs

* `Action`: `Resolve` (default), `Preview`, or `Create`.
* `Base`: optional explicit remote branch.
* `RepoRoot`: optional checkout path.
* `Title`, `BodyFile`, `ReviewedFingerprint`: required for Preview/Create.
  The fingerprint must come from passing
  [functional review](../functional-implementation-code-review/SKILL.md) and
  [security review](../security-implementation-code-review/SKILL.md) plus
  [performance review](../performance-implementation-code-review/SKILL.md) of the
  same complete snapshot. Security and performance reviews may only be skipped
  for verified documentation-only changes, each with a `SkippedDocumentationOnly`
  disposition, file inventory, and rationale; functional review still applies.
  Mixed or uncertain changes require both reviews. The script verifies content
  identity, not review verdicts; the calling workflow must verify all three
  review dispositions before Preview/Create.
* `TaskFiles`: same optional working-file selection used for local review.
* `IssueNumber`: verified positive numeric issue number for issue work; pass it
  explicitly from the issue handoff. The script infers it from
  `feature`, `fix`, `doc`, or `refactor` issue branches when omitted and rejects
  conflicts. Non-issue workflows without an associated issue may omit it.
* `MilestoneNumber`: optional repository milestone number for non-issue work.
  For issue work, the linked issue's milestone is required and cannot be overridden.

## Milestone Gate

Every PR must have a verified milestone. For issue work, inherit the linked
issue's milestone; if it is missing, stop and resolve the issue assignment before
retrying. For non-issue work, use the exact open milestone matching the version
in the source `release/*` branch, or the target `release/*` branch otherwise.
When no unique match exists, ask for a repository milestone number. Do not
create or reopen milestones automatically.

Preview and `-WhatIf` perform no GitHub writes. Include the resolved milestone
in the PR-write approval request. Create assigns it to a new PR or fills a missing
milestone on a verified existing PR. A different existing milestone blocks reuse;
do not replace it automatically.

## Issue Commit References

Every commit created for the associated issue must include `#<issue-number>`
anywhere in its message. The number must match exactly: `#600` does not match
issue 60. Preserve the other applicable commit-message requirements, including
the generated-by footer. Preview the complete message for approval. Use the
verified issue number, not a PR number or a number guessed from text.

```text
fix(api): validate secret requests

Refs #60
```

Use `Refs` for association without automatic issue closure. Do not use
`Fixes`, `Closes`, or `Resolves` unless issue closure is explicitly requested.
PR-body issue linkage is a separate requirement. Do not invent an issue for work
that has none.

Preview/Create check every non-merge commit in the source-only range
`origin/<base>..HEAD` before creating or reusing a PR. Merge commits are excluded
so integration messages are not treated as issue-work commits. A missing or
wrong reference blocks publication, including `-WhatIf`. Report the offending
SHA and request separate approval before rewriting any existing history; do not
automatically amend, rebase, or force-push. Resolve remains routing-only.

## Release Issue Closure

For a `release/*` PR targeting `main`, verify that `main` is the repository's
default branch. GitHub honors PR closing keywords only for the default branch.
If `main` is not the default branch, stop and report that merging this PR
will not automatically close the issues.

1. Inspect the published source-only commits in
  `origin/main..origin/<release-branch>`. Use exact `Refs #<issue-number>`
  markers and the corresponding merged issue PRs to identify the issues whose
  work ships in this release. Verify each number in the repository as an issue,
  not a PR. Do not infer closure from milestone membership or incidental
  mentions. Resolve ambiguous associations before requesting approval.
2. Add an `Issues Closed On Merge` section to the approved PR body with one
  `Closes #<issue-number>` per distinct verified issue, outside code blocks and
  comments. Use `None` when no issues ship. Keep issue PRs targeting `release/*`
  non-closing (`Refs #<issue-number>`).
3. Check that Preview's body contains exactly the verified closing references
  before requesting PR-write approval. After Create or Reuse, check the live
  PR body. If an existing PR is missing the references or has extra ones,
  obtain approval to update its body before reusing it. Do not close issues
  directly; GitHub closes linked open issues when the release PR merges.

## Release Version Gate

For `release/MAJOR.MINOR.PATCH` targeting `main`, Preview and Create,
including `-WhatIf`, check the published source commit. The UI package version
and both lockfile version fields must exactly match the release branch version.
Missing, invalid, or mismatched metadata blocks publication. Update and commit
the version metadata, obtain fresh review, and publish before retrying. Resolve
does not check versions or modify files.

## Invocation And Approval

Run from the repository root:

```powershell
$Routing = & ./.github/skills/create-pull-request/scripts/Invoke-PullRequest.ps1 -Action Resolve
```

Confirm the returned repository, source/base, and routing reason with the user.
`BaseSelectionRequired` requires a user-selected `Base`; it is not permission
to invent a fallback. Resolve routing before local review.

Draft a body from the reviewed snapshot and commit history: issue linkage,
changes, actual validation, and limitations, without secrets or local tracking
artifacts. Preview title/body for approval. Obtain separate commit approval
and named-branch ordinary-push approval, following repository conventions and
staging only reviewed task files. No force-push or implicit publication.

After the reviewed content is published:

```powershell
$Arguments = @{
    Base = $ResolvedBase
    Title = $ApprovedTitle
    BodyFile = $ApprovedBodyFile
    ReviewedFingerprint = $PassingReviewFingerprint
    IssueNumber = $VerifiedIssueNumber
}
$Preview = & ./.github/skills/create-pull-request/scripts/Invoke-PullRequest.ps1 @Arguments -Action Preview
```

Only with PR-write approval, run the same inputs with `-Action Create
-Confirm:$false`. `-WhatIf` previews Create without a GitHub write.

## Outputs

`Resolved` returns context and routing. `Preview` returns title/body and the
verified branch pair. `Created` or `Reused` additionally returns `PullRequest`
(number and `html_url`) and published `Head`; hand these to
[remote review](../request-github-code-review/SKILL.md).
Preview/Create also return the resolved `IssueNumber` (`0` when no issue applies)
and `Milestone` (including its number and title). `Created` or `Reused` requires
verification that the PR has that milestone.

`PullRequestSelectionRequired` requires a user decision about the returned
PRs. Errors block publication. Changed content/routing requires fresh affected
functional, security, and performance review, including reclassification of any
documentation exception. An uncertain creation result requires `Preview` to
inspect server state before any retry. Do not merge, close issues, or request
remote review here.