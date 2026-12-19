---
name: feature
description: Use when starting a new feature, asking where a feature is, resuming one after a break, recording pushback against an earlier phase, promoting a lite feature to full mode, or landing a feature that runs on a project branch, or reopening its acceptance. It is the entry point to the persona workflow of product owner, analyst, architect, developer and user.
---

# Feature

This skill runs the persona workflow for a feature from the outside. It starts features, says where they are, records pushback and promotes lite features. It never does a role's work itself. Each role has its own skill:

| Role | Skill | Phase ids | Artefact in docs/features/<slug>/ |
| --- | --- | --- | --- |
| Product owner | feature-po | po | 01-vision.md |
| Analyst | feature-analyst | analyst | 02-behaviours.md |
| Architect | feature-architect | architect | 03-architecture.md, and ADRs in docs/adr/ |
| Developer | feature-dev | dev-plan, then dev-build | plans under docs/superpowers/plans/<slug>/ and docs/detailed-implementations/<slug>/, then the code |
| User | feature-user | user | 05-runbook.md, 05-user-guide.md, 05-acceptance.md, and the acceptance tests |

All GitHub work goes through `node scripts/feature.mjs`. It exits 0 when all is well, 2 when a gate is closed, and 1 on an error. An error is never a reason to carry on as if a gate were open.

## Ground rules

- One phase at a time. A role finishes, hands off and stops before the next role starts.
- Every handoff is a checkpoint. Stop and suggest a break; never roll on into the next phase.
- Park side issues with the feature-park skill instead of working on them.
- Artefacts are generated. Review feedback and pushback are applied by re-running the role's skill, never by changing files directly.

## Starting a feature

1. Ask for the feature's name in a few words. Ask whether it is small enough for lite mode (one issue, one feature.md and three pull requests) or needs full mode (a sub-issue and pull request for every phase). Suggest lite for a change one person can review in one sitting.
2. Ask who owns it. Default to the current user, from `gh api user --jq .login`.
3. For a full-mode feature, ask where it runs: on trunk, where each phase merges into the default branch, or on its own project branch, where each phase merges into `project/<slug>` and the whole feature reaches the default branch through one landing pull request once it is accepted. Recommend the repository's default: project when `.pencils-down/lifecycle.json` sets `"branchStrategy": "project"`, otherwise trunk. A lite feature always runs on trunk.
4. Run `node scripts/feature.mjs start --name "<name>" --owner <login>`. Add `--project` or `--trunk` for the choice, `--lite` for lite mode, and `--slug <slug>` if the user wants a particular folder name. If it refuses a project branch, show its reason; the feature can start on trunk instead.
5. If it reports that the slug already exists, show the existing issue and ask whether to resume that feature instead.
6. Tell the user the parent issue number, the folder created, the project branch if there is one, and that the next step is the feature-po skill. This is a natural place to stop.

## Moving a feature to a project branch

A full-mode trunk feature can move to a project branch between phases. It never moves back: a project feature is landed or abandoned.

1. Run `node scripts/feature.mjs move --feature <n>`. It refuses while a phase or amendment pull request is open, for a lite feature (promote it first), for a project feature, and where project branches cannot be protected; show its reason.
2. When it moves the feature, tell the user the new branch, and which phases it says are already on the default branch. Those never pass through the landing pull request: say so plainly when the build is among them, and carry on.

## Where am I, and resuming after a break

1. Run `node scripts/feature.mjs status` to list the open features. Ask which one if there is more than one.
2. Run `node scripts/feature.mjs status --feature <n>`.
3. Read the parent issue's comments with `gh api --paginate 'repos/{owner}/{repo}/issues/<n>/comments'`.
   Find the latest handoff and summarise in three lines what was decided, what was passed on, and what the next role should challenge.
4. Name the next skill. If the gate is closed, show the reasons and say what would meet each one.
<!-- pro -->
5. If the next skill is feature-dev or a later one, mention that feature-analyze can check the artefacts so far against each other. It only reports, so it is optional.
<!-- /pro -->

## Recording pushback

Use this when someone finds that an earlier phase's artefact is wrong or incomplete.

1. Work out which earlier phase owns the problem and which phase found it.
2. Fill in `templates/pushback.md` with the problem, where it was found, what it affects and what it blocks. Write it to a scratch file.
3. Run `node scripts/feature.mjs pushback --feature <n> --from <finding phase> --to <earlier phase> --body-file <file>`.
4. This is a checkpoint. Stop, suggest a break, and say that the next step is the earlier role's skill in amendment mode.

## Keeping a project branch current

Only when the feature owner asks; nothing syncs on its own or on a schedule, and being behind fails no check. `node scripts/feature.mjs status --feature <n>` says how far behind the branch is.

1. Run `git fetch origin`, then `git switch -c feature/<slug>/sync-<yyyymmdd> origin/project/<slug>`, using today's date.
2. Run `git merge origin/<default>`. If it stops on conflicts, do not resolve them: name the conflicting files (`git diff --name-only --diff-filter=U`), and leave them for the people who own them. Stop there.
3. Push, and open a sync pull request into `project/<slug>` with the REST API, as persona-common describes, with the AI-Fingerprint footer computed against `origin/project/<slug>`. It closes no issue and carries no Narrative sections.
4. It is reviewed and merged like any other pull request into the project branch. It never reopens acceptance.

## Landing a project feature

A project feature reaches the default branch through one landing pull request, once its user phase is done. It may be opened at any time; its feature-gate check decides when it can merge.

1. Run `node scripts/feature.mjs status --feature <n>`. It names the project branch, and says whether a landing pull request is already open; if one is, keep its fingerprint current as below, show it and stop.
2. Check whether the repository allows merge commits: `gh api 'repos/{owner}/{repo}' --jq .allow_merge_commit`. If it prints `false`, warn the user that a squash or rebase landing drops the branch's commits, and with them the merge commits its decision history cites, and suggest allowing merge commits in the repository's settings. Carry on either way.
3. Run `git fetch origin`, then compute the fingerprint as AGENTS.md describes, with the project branch as `HEAD` and the default branch as `<base>`: `git merge-base origin/<default> origin/project/<slug>`, then hash `git diff` from that merge base to `origin/project/<slug>`.
4. Write the body to a scratch file. It starts with `Closes #<n>`, asks the reviewer to land it with a merge commit, and ends with the AI-Fingerprint footer. It carries no Narrative sections, because each phase's decisions are already recorded.
5. Open it with the REST API, with `head=project/<slug>` and `base=<default>`, and add no narrative-required label:

   ```sh
   gh api -X POST 'repos/{owner}/{repo}/pulls' \
     -f "title=Land feature: <name>" -f "head=project/<slug>" -f "base=<default>" -F "body=@$body_file"
   ```

6. Stop. Never merge it. Tell the user its number, and that its feature-gate check fails while any phase is unfinished or in pushback, or while anything merged into the project branch after acceptance.

**Keep the fingerprint current.** Every merge into the project branch changes the landing pull request's diff, so its AI-Fingerprint footer goes stale and its feature-gate check fails. Do this whenever the user asks to land a feature whose landing pull request is already open, and before it is merged:

1. Run `git fetch origin`, then compute the fingerprint as in step 3: `git merge-base origin/<default> origin/project/<slug>`, then hash `git diff` from that merge base to `origin/project/<slug>`.
2. Replace the footer's hash in the body, and update it with `gh api -X PATCH 'repos/{owner}/{repo}/pulls/<landing>' -F "body=@$body_file"`.

## Reopening acceptance

When a pull request other than a sync or a narrative proposal merges into a project branch after acceptance, the landing check names it. To accept again:

1. Fill in `templates/pushback.md`, saying which merges acceptance did not see. Write it to a scratch file.
2. Run `node scripts/feature.mjs pushback --feature <n> --from user --to user --body-file <file>`.
3. This is a checkpoint. Stop, suggest a break, and say that the next step is feature-user in amendment mode. Its amendment pull request into the project branch is the new acceptance. Once it has merged, recompute the landing pull request's fingerprint, as [Landing a project feature](#landing-a-project-feature) describes.

## Promoting a lite feature to full mode

1. Run `node scripts/feature.mjs promote --feature <n>`. It creates the sub-issues, closes the ones whose sections are done, and lists the numbered files.
2. On a branch named `feature/<slug>/promote`, generate each numbered file from its section of `feature.md`, with the frontmatter that `templates/persona-common.md` describes, and remove `feature.md`. Run `node scripts/feature.mjs check-frontmatter --feature <n>` before committing.
3. Open a pull request that explains the promotion, following the repo's AGENTS.md for the commit and the pull-request body.
4. Stop at the checkpoint and name the next skill.
