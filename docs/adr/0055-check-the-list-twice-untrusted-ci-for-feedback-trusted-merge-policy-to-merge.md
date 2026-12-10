---
status: accepted
date: 2026-12-10
feature: 387
---

# 0055 — Check list changes in CI for feedback, and in the trusted merge policy before merging

Feature: docs/features/relationship-master-list/

## Context

Proposals come from forks (B13). Their checks must need no secrets and no action by a steward to start (B13, Q2), and a list change must merge only with current steward approval (B15). This must hold both before and after the automation setup, and must use each division's own stewards (B26). A `pull_request` workflow runs the fork's own code, which could weaken the check, and GitHub may hold it until a maintainer approves a first-time contributor's run. `merge-policy` runs on `pull_request_target` from default-branch code without that approval. It already treats the candidate as data, and already evaluates steward reviews against `division.json`.

## Decision

- **One validator.** A pure module, `src/relationships.mjs`, validates one list against B7 to B10 and ADR 0054. It also compares a list with its base version (B11, B19), checks that the test list does not overlap the real list (B21), and validates RelationshipNameDeclarations (B6). It never writes files (Q3).
- **Feedback in CI.** A new `relationships` job in `ci.yml` runs `node src/cli.mjs relationships check --base <base sha>` on `pull_request`, with `contents: read` and no secrets. On a push to `main` it runs the check without `--base`.
- **Comparing with a base only for pull requests.** The comparison rules (B11, B19) need `--base`, and only the CI job and the merge policy pass one: the pull request's base commit. Without `--base`, as in `npm run check` or on a push, the command checks the lists at the head on their own: B7 to B10, B21 and the declarations.
- **The initialisation commit.** A new division is initialised in its fresh clone, before branch protection and the automation setup, and the founder commits the result directly, as `docs/agents-start-here.md` already describes. That commit rewrites the list IRIs (ADR 0054), and when the empty-list setup is accepted, it also replaces the starter entries. It is checked head-only, so it passes. From then on, every pull request compares with a base that already carries the division's own IRIs. The setup guide says that this commit must not be opened as a pull request.
- **The authoritative check in `merge-policy`.** `relationships/master-list.json` and `relationships/test-list.json` join the steward-governed paths. When a pull request changes either one, or changes `sources.json` (for registered declarations, ADR 0056), the trusted job fetches both lists, `division.json` and `core/ontology.ttl` at the head commit and at the base commit through the contents API, as data. It runs the default branch's validator on them and fails with every problem listed in the job summary. It then requires current steward approval, as it does for `sources.json`.
- **Before the automation setup.** `.github/CODEOWNERS` gains `/relationships/ <stewards>`, so the blanket code-owner review covers the list. `init-division` already rewrites every CODEOWNERS line with the new division's stewards (B26).
- A list change may share a pull request with other authored changes (U14), but never with generated `dist/` changes, which the merge policy already refuses.

## Consequences

- A fork's pull request gets an authoritative result without anyone approving a workflow run. The CI job adds earlier, line-level feedback once it is allowed to run.
- The validator must stay dependency-free, so the trusted job needs only `npm ci --ignore-scripts`, as it does today.
- Changing the list's rules means changing `src/relationships.mjs` on the default branch. A pull request cannot loosen the rules that judge it.

## Alternatives considered

- **CI only.** The fork's code judges itself, and runs may wait for approval. Rejected (Q2).
- **Run the candidate's validator in `pull_request_target`.** That runs untrusted code with a token. Rejected (Q2).
- **A separate workflow.** The merge policy already holds the trusted pattern and the steward rules. A second trusted workflow would duplicate both. Rejected.
