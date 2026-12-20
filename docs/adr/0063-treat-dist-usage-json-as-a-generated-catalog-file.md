---
status: accepted
date: 2026-12-20
feature: 441
---

# 0063 — Treat `dist/usage.json` as a generated catalog file

Feature: docs/features/usage-projection/

## Context

The check must fail when the published projection is stale (B18), and the scheduled sync must publish it in its generated-only pull request, which may merge automatically when a trusted fresh build matches every generated file (B21, U12). Four places hard-code the generated files today: `names` in `src/output.mjs` and `src/verify-refresh.mjs`, and the `generated` sets in `src/merge-policy.mjs` and `src/refresh-policy.mjs`. `src/refresh-body.mjs` decides whether there is anything to propose from `git diff --name-only -- dist/`, which does not list an untracked new file. GOVERNANCE.md keeps authored and generated changes in separate pull requests. The projection is only ever published in the division repository (B24, U11).

## Decision

- `dist/usage.json` joins the generated files in all four places. `npm run build` writes it with the others, atomically, and `npm run check` fails and names it when it differs from a fresh build (B18).
- `verifyRefresh` requires it to be a regular file that matches the fresh build byte for byte, like the other three (B21).
- A change that touches only `dist/usage.json`, or `dist/usage.json` with the catalog files, is a generated change. Usage records never change a linked concept, so they never by themselves move a refresh from automatic to review. Linked-concept drift is still judged from `dist/catalog.json` and `dist/combined.nq`, unchanged.
- `refresh-body.mjs` detects changed and new files under `dist/` from `git status --porcelain -- dist/`, so the first projection is proposed. The pull request body gains one line per source whose usage status or record count changed.
- Nothing copies the projection elsewhere: the Pages workflow publishes only `site/`, and the workspace bundle reads only `dist/catalog.json` and `dist/combined.nq` (B24).

## Consequences

- Mixing `dist/usage.json` with authored files is refused, like the other generated files.
- A source owner's consent change, which is authored, reaches the projection through the next sync rather than in the same pull request.
- Readers of the division repository, and only they, can read the projection, whatever the division's visibility.

## Alternatives considered

- **Require steward approval for every projection change.** Safer on paper, but consent is already reviewed where it is given, and a steward cannot judge a source's code evidence any better than the build that verified it. It would also stop routine syncs merging automatically.
- **Publish the projection in a separate workflow or branch.** It would drift from the catalog it names by SHA-256 (B20).
