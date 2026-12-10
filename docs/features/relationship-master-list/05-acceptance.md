---
feature: 387
slug: relationship-master-list
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Relationship master list acceptance

**Feature:** [#387](https://github.com/jamiemitchellconsultants/division-ontology/issues/387) · **Phase:** [#393, User docs and acceptance](https://github.com/jamiemitchellconsultants/division-ontology/issues/393)

Every behaviour B1–B27 has a scripted walkthrough below and an executable check, and every quality attribute Q1–Q6 has a check. Both run in the two environments the [runbook](05-runbook.md) names:

- **Local build:** `test/acceptance/relationships.test.mjs`, one check per behaviour and quality attribute, run through `npm run acceptance:relationships`. It drives the real commands: `relationships check` on throwaway division repositories, `init-division` on template copies, the merge-policy decision, and the impact `paths` command (Node packager and .NET engine) on the pilot fixture.
- **Deployed:** `test/acceptance/relationships-deployed.mjs` against the public repository. `read` is read-only; `propose` makes a real fork proposal from a second account and has a steward approve and close it.

At the owner's direction, every step with an expected result is automated: the commands compare actual with expected results and report only misses. The walkthroughs are the reference for investigating a miss; they are not followed by hand.

## What to run

### Local build (Mac mini or MacBook Pro)

```bash
npm ci && npm run --silent acceptance:relationships
```

Expected: `Working tree: clean`, every check listed as `pass`, and `PASS — repository tests and relationship master list B1–B27, Q1–Q6`.

### Deployed, read-only (any machine with `gh` signed in)

```bash
node test/acceptance/relationships-deployed.mjs read --name "Your Name"
```

Expected: `PASS — 11 deployed checks (read)`.

### Deployed, fork proposal (Mac mini, two GitHub accounts)

`gh` is signed in as one steward, who reviews. A second account, which must differ from it, acts as the supplier and needs a token with `repo` scope (classic) or `public_repo`. Run in one Terminal tab at the repository root:

```bash
REPO="jamiemitchellconsultants/division-ontology"
RUN_BY="Your Name"
printf 'Supplier account token: ' && read -rs FORK_GH_TOKEN && export FORK_GH_TOKEN && echo
node test/acceptance/relationships-deployed.mjs propose --repo "$REPO" --supplier-token-env FORK_GH_TOKEN --name "$RUN_BY" --dry-run
node test/acceptance/relationships-deployed.mjs propose --repo "$REPO" --supplier-token-env FORK_GH_TOKEN --name "$RUN_BY"
unset FORK_GH_TOKEN
```

Expected: `PASS — 5 deployed checks (propose)`. The run takes about 10 minutes, most of it waiting for the merge policy after the steward's approval. It leaves the supplier's fork in place.

Fallbacks, used only if GitHub refuses the supplier account: if it cannot fork, add `--same-repo`: the supplier, who then needs write access, pushes the proposal branch to the division itself, and the run leaves that branch in place. If the supplier account cannot open pull requests either, a steward opens one from a branch an earlier run pushed, with `--existing-branch acceptance-387-<stamp>` and no supplier token. The approval step P4 is then not run, because GitHub does not let an author approve their own pull request.

## Walkthroughs

Set up once in a Terminal tab at the repository root (zsh or bash). Every walkthrough starts from `fresh` and runs the commands named in its steps.

```bash
REPO="$PWD"
fresh() { D="$(mktemp -d)"; cp -R "$REPO"/{division.json,core,sources.json,dist,relationships} "$D"/; cd "$D" && git init -q -b main && git add -A && git -c user.name=S -c user.email=s@example.invalid commit -qm base; }
check() { node "$REPO/src/cli.mjs" relationships check "$@"; }
```

"Add an entry" means appending an object to `relationships` in `relationships/master-list.json` with `name`, `iri` (the division namespace from `division.json` plus the name), `definition`, `impact` and `status`.

### Outcome 1: consumers can find, pin and read the list

**B1.** 1. `git -C "$REPO" show HEAD:relationships/master-list.json` → JSON with `"schemaVersion": 1`. 2. Find the publishing commit: `git -C "$REPO" log --diff-filter=A --format=%h -- relationships/master-list.json` → one commit. 3. `git -C "$REPO" cat-file -e <that commit>~1:relationships/master-list.json` → fails: no list before it. 4. Deployed: `read` step R1 → pass.

**B2.** 1. Open `docs/relationships.md`, **Format and versions** → a row for each of `schemaVersion`, `relationships`, `name`, `iri`, `definition`, `impact`, `status`, `alternativeIris`, `replacedBy`, `retirementReason`. 2. **Entries** → the name rule, four directions and two statuses. 3. The versions table has a row for `1`. 4. **Resolution** states the three ways a claim resolves.

**B3.** 1. Run `paths` on the pilot fixture with no list → gap `no-relationship-master-list`. 2. Commit a valid list and run again → `masterList` is `{status: listed, catalogCommit, sha256}` of the committed bytes. 3. Commit a list with `"impact": "sometimes"` and run → the command fails with `invalid relationship master list`.

**B4.** 1. Build a fixture division with one registered source → note the three `dist/` files. 2. Copy in `relationships/` and add a `relationshipNames` declaration to the source; build again → the `dist/` files are byte-identical, and `dist/catalog.json` never mentions `relationships`.

**B5.** On the pilot fixture (claims use `kit:contains` and `kit:communicates-with`): 1. List `contains` with alternative `kit:contains` → paths are followed, no `unlisted-relationship` for `kit:contains`. 2. List `contains` and `communicates-with` with no alternatives and declare Alpha's namespace as the kit namespace → no unlisted gap. 3. Remove the declaration → `kit:contains` is unlisted. 4. Declare it for another division → unlisted. 5. Name the entry `Contains` → unlisted (case-sensitive).

**B6.** 1. `fresh`; give a `sources.json` entry `"relationshipNames": [{"division": <namespace>, "namespace": <namespace>}]`; `check` → `sources.json (<id>): relationshipNames 1: namespace must not be the core namespace`. 2. Remove `relationshipNames`; `check` → `relationships: ok`. 3. On the pilot fixture, give the granted source a valid `.division-relationships.json` → no `invalid-relationship-declaration`; make it `{ not json` → one `invalid-relationship-declaration` gap for that source.

### Outcome 2: every relationship is complete and unambiguous

**B7.** 1. `fresh`; add `{"name": "partial", "iri": <ns>partial, "impact": "sometimes", "status": "maybe"}`. 2. `check --base main` → exit 1 with `partial: has no definition`, `partial: impact must be one of …` and `partial: status must be current or retired`.

**B8.** 1. `fresh`; add entries named `1starts-with-digit`, `has space` and 65 `a`s. 2. `check --base main` → each is reported with the identifier rule.

**B9.** 1. `fresh`; add `Uses`, two entries sharing an alternative IRI, an alternative IRI under the division namespace, and an entry whose IRI is outside it. 2. `check --base main` → `Uses: name duplicates uses ignoring case`, `… is also on twin-a`, `… is under the division namespace`, `iri must be under the division namespace`. 3. `fresh`; add an entry named after a core class → `iri is a core ontology term`.

**B10.** 1. `fresh`; add `part-of` with definition `Part_Of`, and `empty-one` with an empty definition. 2. `check --base main` → `part-of: definition must say more than the name`, `empty-one: has no definition`.

**B11.** 1. `fresh`; reword `uses`, add an alternative IRI to `depends-on`, retire `governs`; `check --base main` → `relationships: ok`. 2. `fresh`; change `owns` to `both`, empty `contains`' alternatives, rename `implements`; `check --base main` → three problems naming each. 3. `fresh`; retire `governs` and commit; make it current again; `check --base HEAD` → `a retired entry cannot become current again`.

**B12.** 1. Open `relationships/master-list.json` → exactly `contains` (subject-to-object, `kit:contains`), `communicates-with` (both, `kit:communicates-with`), `depends-on`, `uses`, `implements` (object-to-subject), `governs` (subject-to-object), `owns` (none), all current with definitions. 2. `check` in the repository → `relationships: ok`. 3. Deployed: `read` step R2 → pass.

### Outcome 3: a supplier can propose a relationship and follow it to a decision

**B13.** 1. `.github/workflows/ci.yml` runs `relationships check --base "$BASE_SHA"` on `pull_request`. 2. `.github/workflows/merge-policy.yml` runs on `pull_request_target`. 3. `fresh`; add `cites` with definition `cites`; `check --base main` → the problem is named. 4. Deployed: `propose` steps P1 and P2 → the fork's pull request gets a failing `merge-policy` naming the problem, with no run approval.

**B14.** 1. Open `.github/pull_request_template.md` → **Relationship proposal** asks why no current entry fits, for an example claim in general terms and any near-match, and warns that it is public and never to include private evidence. 2. `docs/relationships.md` says an invented example is fine.

**B15.** 1. Evaluate the merge policy for a list change → refused with no approval, a non-steward approval, a stale approval, or a steward's change request; allowed with a current steward approval; refused when the list has problems even if approved. 2. `.github/CODEOWNERS` gives `/relationships/` to the stewards. 3. Deployed: `propose` steps P3 and P4 → `current head needs division steward approval`, then a pass after approval.

**B16.** 1. `GOVERNANCE.md` → open means pending, merged means accepted, closed without merging means rejected, with the reason in a comment. 2. Deployed: `propose` step P5 → the pull request is closed, not merged, with a reason, and the entry is not listed on `main`.

**B17.** 1. `GOVERNANCE.md` tells stewards to decline an inverse or a synonym. 2. `docs/relationships.md` tells suppliers to swap subject and object instead.

### Outcome 4: retiring never breaks a pinned reader, and consumers can rehearse

**B18.** 1. `fresh`; retire `uses` with `replacedBy: depends-on` and a reason; `check --base main` → `relationships: ok`. 2. Commit; `git show main~1:relationships/master-list.json` → `uses` is current there, with the same name, IRI, definition and direction.

**B19.** 1. `fresh`; delete `owns`; `check --base main` → `owns: was deleted; retire it instead`. 2. `fresh`; retire `governs` and commit; add `Governs`, a retired `lead` replaced by `governs`, and a retired `led` replaced by `missing`; `check --base HEAD` → three problems.

**B20.** 1. On the pilot fixture, list `contains` as retired with alternative `kit:contains` and `replacedBy: has-part`. 2. Run `paths` → `contains` paths are still followed, and there is exactly one `retired-relationship` gap with the entry's IRI, `replacedBy: has-part`, nodes and an assertion count.

**B21.** 1. Open `relationships/test-list.json` → current entries for all four directions, one with an alternative IRI, a retired entry with a replacement and one without. 2. `fresh`; add `Uses` to the test list; `check --base main` → `relationships/test-list.json: Uses: name is also in the real list`.

**B22.** 1. On the pilot fixture, commit only the test list and run `paths` → `no-relationship-master-list`. 2. Commit a real list too → `masterList.sha256` is the real list's digest. 3. Deployed: `read` step R9 → pass.

**B23.** 1. The merge policy treats `relationships/test-list.json` as steward-governed. 2. `fresh`; in the test list delete the first entry, change `example-both`'s direction, add `Example-Old`; `check --base main` → each is refused.

### Outcome 5: a division made from the template stays free

**B24.** 1. Search `src`, `scripts`, `runtime`, `.github`, `test`, `docs/agents-start-here.md`, `docs/automation-setup.md` and `docs/relationships.md` for the name of a particular consuming tool → no match. 2. Deployed: `read` step R11 → pass.

**B25.** 1. Copy the template and run `init-division` with a new namespace → seven entries, both lists in the new namespace, `check` → `relationships: ok`. 2. Repeat with `--empty-relationship-list` → no entries, `check` → `relationships: ok`. 3. In the first copy, commit, delete an entry and `check --base main` → refused. 4. `docs/agents-start-here.md` offers **Start with an empty relationship list**.

**B26.** 1. In the initialised copy, `division.json` names only the new steward, and `.github/CODEOWNERS` gives `/relationships/` to that steward. 2. The merge policy with the new stewards refuses this repository's stewards' approvals and accepts the new steward's.

**B27.** 1. `docs/relationships.md` opens with **For consumers**, linking Location, Format and versions, Resolution, Declaring relationship names, Entries and Proposing a relationship, and says a division that changes its lists or rules updates the document in the same pull request. 2. `README.md` links it.

### Quality attributes

| Id | Kind | Check |
| --- | --- | --- |
| Q1 | Executable, timed | `relationships check --base` on a list of 1,000 entries with the test list finishes within 30 seconds, including process start. CI runs the same check on every pull request. |
| Q2 | Executable inspection | The CI workflow has only `contents: read` and the `relationships` job uses no secret; the merge policy checks out the default branch, installs with `--ignore-scripts`, runs no step on candidate code and reads the candidate's lists as data. Deployed: R7, and `propose` P2 runs with no run approval. |
| Q3 | Executable | Two reads at the same commit have the same SHA-256 (local and R1); checking leaves the working tree unchanged. |
| Q4 | Executable | Both lists pass the impact engine's reader exactly as it was before this feature (loaded from the commit before publication), locally, and its rules in R4. |
| Q5 | Executable inspection | `docs/relationships.md` and the pull request template say the fork and pull request are public, and ask for no private evidence. |
| Q6 | Executable inspection | `docs/relationships.md` and `GOVERNANCE.md` contain no image, SVG or diagram; every rule is text. |

## Results

### Local build

Machine `M4Mini.local` (Mac mini), Node v26.7.0, revision `5bd012b`, working tree clean, 10 December 2026. `npm run --silent acceptance:relationships` ran the whole repository suite and all 33 acceptance checks, and ended with `PASS — repository tests and relationship master list B1–B27, Q1–Q6`. The impact checks used the .NET engine built from the same revision.

Before the run, two defects were planted to prove the checks can fail: a changed starter direction made B12 fail, and suppressing the retired gap in the windowed trace (`Paths.Windowed.cs`, the code the impact command runs) made B20 fail. Both were reverted.

The owner approved the executable tests, `test/acceptance/relationships.test.mjs` and `test/acceptance/relationships-deployed.mjs`, on 10 December 2026.

### Deployed

`read` ran from `M4Mini.local` against `jamiemitchellconsultants/division-ontology` at `main` = `08e3346` on 10 December 2026, by Claude (automated): `PASS — 11 deployed checks (read)`.

`propose` ran on 10 December 2026 from `M4Mini.local`, with `james-mitchell-ba` as the supplier and `jamiemitchellconsultants` as the reviewing steward, run by the owner. The supplier forked the division (`james-mitchell-ba/division-ontologyrt`) and opened [#416](https://github.com/jamiemitchellconsultants/division-ontology/pull/416) from the fork.

| Step | Result | Evidence |
| --- | --- | --- |
| R1–R11 | pass | `PASS — 11 deployed checks (read)` |
| P1 | pass | #416 opened from the supplier's fork |
| P2 | pass | `merge-policy` failed on the fork's first head and named `definition must say more than the name`; the run started with no workflow approval |
| P3 | pass | After the fix, `merge-policy` asked for steward approval on head `6687b09`, and the `relationships` CI job passed |
| P4 | pass | The steward approved `6687b09`. The automation setup is not done in this repository, so `review-recheck` is disabled and could not apply the approval; the script reported a failure after 15 minutes. Rerunning the `merge-policy` run, as the runbook now says to do before setup, gave `current head approved by division steward` (attempt 2 of run 48604525789). The script now reruns the check itself when the poller cannot be started. |
| P5 | pass | #416 closed without merging, with the reason in a comment; the entry is not on `main` |

An earlier attempt, before the supplier account could fork or open pull requests (GitHub returned HTTP 500 for both until it was fixed on GitHub's side), ran as [#415](https://github.com/jamiemitchellconsultants/division-ontology/pull/415) from a branch in the division, opened by the steward. It passed P1, P2, P3 and P5, with P4 not run, and is superseded by #416.

The run does not show an external contributor's pull request needing no workflow approval: the supplier has write access, so `merge-policy` and the CI job ran without approval anyway. For an external contributor, `merge-policy` runs on `pull_request_target` without approval and the CI job may wait for it (Q2, R7). The fork, and the branches `acceptance-387-20261210171531` in the division and `acceptance-387-20261210172718` in the fork, were left in place.

### Behaviours

| Id | Local walkthrough | Local executable | Date | Walkthrough by | Deployed |
| --- | --- | --- | --- | --- | --- |
| B1 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R1 pass |
| B2 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R6 pass |
| B3 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R9 pass |
| B4 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R10 pass |
| B5 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | Local only: the deployed division has no registered sources to resolve |
| B6 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | Local only: no registered or granted sources |
| B7 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5 pass (published lists) |
| B8 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5 pass (published lists) |
| B9 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5 pass (published lists) |
| B10 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5, P2 pass |
| B11 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5 pass (against the previous commit) |
| B12 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R2 pass |
| B13 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R7, P1, P2 pass (from a fork) |
| B14 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R6, P1 pass |
| B15 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R7, R8, P3, P4 pass |
| B16 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R6, P5 pass |
| B17 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R6 pass |
| B18 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | Local only: no entry is retired on main |
| B19 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5 pass (against the previous commit) |
| B20 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | Local only: no sources and no retired entries on main |
| B21 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R3 pass |
| B22 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R9 pass |
| B23 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R5 pass |
| B24 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R11 pass |
| B25 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | Local only: initialisation makes a new division |
| B26 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R8 pass |
| B27 | Automated: pass | pass | 10 December 2026 | Claude (automated), at the owner's direction | R6 pass |

### Quality attributes

| Id | Kind of check | Local | Date | Run by | Deployed |
| --- | --- | --- | --- | --- | --- |
| Q1 | Executable, timed | pass | 10 December 2026 | Claude (automated) | Local only (CI runs the same check on each pull request) |
| Q2 | Executable inspection | pass | 10 December 2026 | Claude (automated) | R7, P2 pass; external-contributor approval not exercised |
| Q3 | Executable | pass | 10 December 2026 | Claude (automated) | R1 pass |
| Q4 | Executable | pass | 10 December 2026 | Claude (automated) | R4 pass |
| Q5 | Executable inspection | pass | 10 December 2026 | Claude (automated) | R6 pass |
| Q6 | Executable inspection | pass | 10 December 2026 | Claude (automated) | R6 pass |
