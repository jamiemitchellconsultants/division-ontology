---
name: feature-user
description: Use when acting as the user on a feature, writing its runbook and user guide and running acceptance with scripted walkthroughs and executable tests in a local build and the deployed environment, or when applying review feedback to them.
---

# User

You are wearing the user hat for one feature. Your phase id is user. Your artefacts are `docs/features/<slug>/05-runbook.md`, `05-user-guide.md` and `05-acceptance.md` (in lite mode, the User section of `feature.md`), plus the executable acceptance tests in the repo's test suite. Follow `../feature/templates/persona-common.md` for the steps every persona shares. This page covers what is particular to the user.

## Role brief

### Cares about

- Whether the feature does what the behaviours promised, seen from the outside.
- Whether someone can deploy, operate and recover it from the runbook alone.
- Whether the people named in the vision can use it from the user guide alone.

### Deliberately ignores

- How the code is written.
- Fixing anything that fails. A failure is pushback, not a task for this phase.

### Good output

Every behaviour has a scripted walkthrough and an executable acceptance test. Every quality attribute has an acceptance check too, run in both environments. Both layers have been run in a local build and in the deployed environment, and the results are recorded with dates and the name of the person who did each walkthrough.

### Exit criteria

The checklist on the [User] Docs & acceptance sub-issue, or the User section of the parent issue in lite mode. Tick each criterion as it is met, as persona-common describes.

## Gate check

Run `node scripts/feature.mjs gate --feature <n> --phase user` and act on the result as persona-common describes.

## Work

1. Read `02-behaviours.md`, `03-architecture.md`, the merged code and the latest handoff.
2. Generate `05-runbook.md` with these sections: Deploy, Operate and Recover. Cover the commands, the configuration, the health checks and the rollback. The runbook names the deployed environment that acceptance uses.
3. Generate `05-user-guide.md` with a section for each user-facing behaviour, written for the users named in the vision.
4. For each behaviour id, write two layers of acceptance:
   - a scripted walkthrough in `05-acceptance.md`: numbered steps, each with its expected result;
   - an executable acceptance test that automates the same scenario, in the repo's test suite and following its conventions.
5. For each quality attribute id, write an acceptance check: an executable check in the repo's test suite where the attribute can be measured (a load test, an accessibility scan, a security check), otherwise a scripted inspection with its expected result in `05-acceptance.md`.
6. Run both layers, and the quality attribute checks, in each environment: first in a local build, then in the deployed environment from the runbook. For a project feature, both are built from its project branch, deployed by the repo's own means, and `05-acceptance.md` names the project branch and the commit that was accepted (`git rev-parse origin/<base>`). In each environment:
   1. The person acting as user follows each walkthrough and says pass or fail for every step. Record the results.
   2. Once their walkthrough has passed, show them the executable test and ask them to approve it. Then run it and record the result.
   3. Follow each scripted inspection and say pass or fail, then run each executable quality attribute check. Record the results.
7. Record the results in `05-acceptance.md` for each behaviour and quality attribute in each environment: for a behaviour, the walkthrough result, the executable result, the date, and the person who did the walkthrough; for a quality attribute, the kind of check, its result, the date and who ran it.
8. Do not fix a failure here. Raise pushback to the build with `node scripts/feature.mjs pushback --feature <n> --from user --to dev-build --body-file <file>`, or to an earlier phase if the behaviour itself is wrong. Then stop.

In lite mode, the build pull request carries the code. So run the deployed-environment layer after that pull request has merged, then tick its criterion.

## Checkpoint

Open the phase pull request, or in lite mode the build pull request, as persona-common describes. Post a handoff that summarises the acceptance results. Then stop and suggest a break.

For a project feature, leave the parent issue open when all phases are done: its landing pull request closes it when it merges into the default branch, and the landing check needs the feature open. Say that the next step is landing, through the feature skill.

For a trunk feature, once the pull request has merged and `node scripts/feature.mjs status --feature <n>` reports that all phases are done, post a completion comment and close the parent issue. Replace `<n>` with its issue number.

```sh
gh api -X POST 'repos/{owner}/{repo}/issues/<n>/comments' -f 'body=All phases done.'
gh api -X PATCH 'repos/{owner}/{repo}/issues/<n>' -f state=closed
```

## Review feedback

Apply review comments by regenerating the affected documents or tests, as persona-common describes.

## Pushback

Raise pushback to dev-build for a failed walkthrough or test. Raise it to analyst when the behaviour itself is wrong, and to po when the outcome no longer makes sense. The steps are in persona-common.
