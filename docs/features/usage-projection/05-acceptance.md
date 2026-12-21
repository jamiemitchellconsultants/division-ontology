---
feature: 441
slug: usage-projection
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Usage projection acceptance

**Feature:** [#441](https://github.com/jamiemitchellconsultants/division-ontology/issues/441) · **Phase:** [#447, User docs and acceptance](https://github.com/jamiemitchellconsultants/division-ontology/issues/447)

Every behaviour B1–B27 has a scripted walkthrough below and an executable check, and every quality attribute Q1–Q6 has a check. Both run in the two environments the [runbook](05-runbook.md) names:

- **Local build:** `test/acceptance/usage-projection.test.mjs`, one check per behaviour and quality attribute, run through `npm run acceptance:usage`. It drives the real division `build` and `check` on throwaway divisions whose registered and granted sources are real git repositories carrying the usage fixture graph (`test/fixtures/usage/source-graph.mjs`), plus the merge and refresh policies and the published documentation.
- **Deployed:** `test/acceptance/usage-projection-deployed.mjs read` against the public repository. It is read-only.

As for the relationship master list, every step with an expected result is automated: the commands compare actual with expected results and report only misses. The walkthroughs are the reference for investigating a miss; they are not followed by hand. The owner's confirmation that this applies to this feature too is asked for on the user-phase pull request.

## What to run

### Local build

```bash
npm ci && npm run --silent acceptance:usage
```

Expected: `Working tree: clean`, every acceptance check listed as `pass`, and `PASS — repository tests and usage projection B1–B27, Q1–Q6`. Without the .NET SDK, the 19 impact engine tests fail as they do on `main`, and the run ends with those failures instead of the `PASS` line; the acceptance checks are unaffected.

### Deployed, read-only (any machine with `gh` signed in)

```bash
node test/acceptance/usage-projection-deployed.mjs read --name "Your Name"
```

Expected: `PASS — 9 deployed checks (read)`. `--ref` reads another branch or commit, and `--repo` another division.

| Step | Checks | Behaviours |
| --- | --- | --- |
| R1 | `dist/usage.json` exists and passes the version 1 format | B1, B19 |
| R2 | `catalog.sha256` is the SHA-256 of `dist/catalog.json` at the same commit | B20 |
| R3 | `division.namespace` is the namespace in `division.json` | B20 |
| R4 | Every catalog source is listed once, with the catalog's commit | B1, B5 |
| R5 | The bytes are the canonical serialisation, and a second read is identical | B17, Q2 |
| R6 | `docs/usage-projection.md` has one valid example and no images | B19, Q6 |
| R7 | The Pages workflow uploads only `site/`, and no workflow reads `usage.json` | B24 |
| R8 | The last commit to `dist/usage.json` came from a merged pull request that changed only `dist/` and passed `merge-policy` | B21 |
| R9 | A clone at the commit passes the clone's own `node src/cli.mjs check` | B18, Q5 |

## Walkthroughs

Each walkthrough starts from a throwaway division made from this repository's template files, with sources added as git repositories. "The fixture graph" is the source graph in `test/fixtures/usage/source-graph.mjs`: components `orders-api` and `pg`, a direct `depends-on` between them and the same assertion inferred, an assertion using the source's own `reads-from` relationship, a source-file `implements` assertion, a symbol `calls` symbol assertion, decisions `adr-1` (accepted) and `adr-2` (proposed), and a definition and a file holding distinctive secret text. "Register with consent" means a `sources.json` entry with `"publishUsage": true`; "grant with consent" means the source's root holds `.division-usage.json` with `{ "schemaVersion": 1, "publishUsage": true }`. Each step runs `node src/cli.mjs build` unless it says otherwise, and reads `dist/usage.json`.

### Outcome 1: a maintainer can see which source repositories evidence a technology or pattern

**B1.** 1. Build a division with no sources → a projection that passes the format, with `sources: []`. 2. Register one source without consent → it is listed `not-published`, `consent-absent`. 3. Deployed: R1, R4 → pass.

**B2.** 1. Register the fixture graph with consent → the source is `available`. 2. Find record `a-depends` → subject `orders-api`, relationship `kit:depends-on`, object `pg`. 3. The `orders-api` node has label `orders-api` and kind `kit:component`. 4. Every assertion's subject and object is in `nodes`.

**B3.** 1. Same build → `a-implements` (source-file implements component) is a record; `a-calls` (symbol calls symbol) is not.

**B4.** 1. Same build → record `a-own-relationship` carries `https://example.test/booking/relationships#reads-from` unchanged.

**B5.** 1. Register one source and grant another, both with consent. 2. The registered entry has `origin: registered`, its configured URL, and the commit `dist/catalog.json` records. 3. The granted entry has `origin: granted`, `https://github.com/<id>` and the source's head commit. 4. Deployed: R4 → pass.

**B10.** 1. Register the fixture graph with consent → `adr-1` and `adr-2` are `decision` records with `selected-document` evidence, and their nodes carry design statuses accepted and proposed.

**B27.** 1. Register and grant the fixture graph with consent, and set `usageKinds` in `division.json` to `kit:source-symbol` and `https://example.test/kinds#service`. 2. Both sources' records are exactly `a-calls`, `adr-1` and `adr-2`, and `leftOut` is `{inferred: 2, noUsageKind: 3, noCoveredEvidence: 0}`. 3. The build log has one line: `usage kinds: https://example.test/kinds#service is not an Ontology Kit kind`.

### Outcome 2: every published usage claim can be checked against its source

**B6.** 1. Register the fixture graph with consent. 2. For every evidence entry, `git rev-parse <commit>:<path>` in the source equals `blobId`, the file's line count equals `lineCount`, and `1 ≤ startLine ≤ endLine ≤ lineCount` → at least six entries checked. 3. `a-implements` cites `src/no-final-newline.ts`, line count 2, end line 2.

**B7.** 1. Register a fixture graph with an assertion whose only evidence is under `vendor/`, which the graph does not mark covered. 2. The source is still `available`; no evidence path starts with `vendor/`; `a-vendored` is not a record; `leftOut.noCoveredEvidence` is 1. 3. The build log has exactly `<id>: coverage: dropped 1 evidence entry outside covered areas`.

**B8.** 1. Register the fixture graph with consent → every assertion record has `basis: direct`; `a-depends-inferred` and `a-only-inferred` are not records.

**B9.** 1. Same build → `leftOut` is `{inferred: 2, noUsageKind: 1, noCoveredEvidence: 0}`.

### Outcome 3: nothing is published without the source owner's consent

**B11.** 1. Register one source and grant another, neither with consent, both with a graph that is not valid Turtle. 2. Both are `not-published`, `consent-absent`. 3. The build log is empty: neither graph was read.

**B12.** 1. Register with consent → `available`. 2. Evaluate the merge policy for a change to `sources.json` with no reviews → not allowed. 3. `AGENTS.md` says to set `"publishUsage": true` only with the source owner's confirmation.

**B13.** 1. Grant the fixture graph with consent → `available`, its import status in the catalog is `current`, and `sources.json` still lists no sources.

**B14.** 1. Grant with consent and build. 2. Commit `{ "schemaVersion": 1, "publishUsage": false }` to the source and build → `not-published`, `consent-absent`, no records. 3. `docs/usage-projection.md` and `GOVERNANCE.md` say earlier projections stay in git history.

**B15.** 1. Register the fixture graph with consent and another source with an invalid graph. 2. The projection contains neither secret text nor the loader's message. 3. The build log has `example/broken: graph-invalid: …`.

**B24.** 1. `.github/workflows/pages.yml` uploads only `site`. 2. No file under `src/workspace`, `site` or `.github/workflows` mentions `usage.json`. 3. Deployed: R7 → pass.

**B25.** 1. Register with `"publishUsage": "yes"`, and grant with consent plus a `note` key. 2. The registered source is `not-published`, `consent-invalid`; the granted source is `available`. 3. The build log is exactly `<registered>: consent-invalid: publishUsage in sources.json must be true or false, not a string` and `<granted>: consent: .division-usage.json keys not used: note`.

**B26.** 1. Grant with consent and `divisions` naming this division's namespace → `available`. 2. Name only `https://other.example/division#` → `not-published`, `consent-absent`, and the build log says `.division-usage.json names other divisions, not <namespace>`.

### Outcome 4: the converter can trust and replay what it reads

**B17.** 1. Register and grant with consent and build. 2. Build again → `dist/usage.json` is byte-identical, and equals its own two-space JSON serialisation with a final newline. 3. Deployed: R5 → pass.

**B18.** 1. Register with consent, build, then `node src/cli.mjs check` → passes. 2. Commit an unrelated file to the source; `check` → fails naming `usage.json`. 3. Build, then `check` → passes. 4. Deployed: R9 → pass.

**B19.** 1. Register with consent → the projection passes the format; adding an unknown top-level field fails it. 2. The JSON under **Example** in `docs/usage-projection.md` passes the format. 3. Deployed: R1, R6 → pass.

**B20.** 1. Same build → `division.namespace` is the division's namespace and `catalog.sha256` is the SHA-256 of `dist/catalog.json`. 2. Deployed: R2, R3 → pass.

**B21.** 1. Classify a refresh whose only change is `dist/usage.json` → `automatic`. 2. The merge policy allows `dist/usage.json` with `dist/catalog.json` and no reviews, and refuses `dist/usage.json` with `README.md`. 3. Deployed: R8 → pass.

### Outcome 5: gaps stay visible

**B16.** 1. Register with consent three sources: one with `sourceGraph.enabled` true and no graph, one with it false, and one with an invalid graph. 2. They are `unavailable`/`graph-absent`, `unavailable`/`graph-not-enabled` and `invalid`/`graph-invalid`. 3. The build succeeds and the catalog lists all three sources.

**B22.** 1. Grant with consent and build. 2. Revoke the grant and build → the entry is flagged `stale: true` and is otherwise identical, records included. 3. `check` → passes.

**B23.** 1. Register sources that are available, not consented, consent-invalid, graph disabled and graph invalid, and a granted source with consent; build, revoke the grant, build. 2. Every source's status, reason and stale flag combination is distinct, the stale source is `available` with `stale: true`, and the projection passes the format.

### Quality attributes

| Id | Kind | Check |
| --- | --- | --- |
| Q1 | Executable, timed | Build a division with the reference graph (10,000 nodes, 50,000 assertions) registered without and then with consent; the projection has 50,000 records, and the difference in build time is at most 60 seconds. |
| Q2 | Executable | Build the same division in a cloned root → `dist/usage.json` is byte-identical (local, B17), and deployed R5. CI builds on Linux. |
| Q3 | Executable | Register and grant the fixture graph with consent → the projection contains `orders-api` but neither secret text. |
| Q4 | Executable | Every evidence entry of every record, with uncovered evidence in the fixture, verifies against its source at the pinned commit; at least 12 entries checked. |
| Q5 | Executable | `dist/catalog.json`, `catalog.md` and `combined.nq` are byte-identical with and without consent (commit hashes masked), and the catalog never mentions usage. Deployed: R9. |
| Q6 | Executable inspection | `docs/usage-projection.md` and `GOVERNANCE.md` contain no image, SVG or diagram; the format document names every status, reason, setting and variable, and has exactly one **Example**. Deployed: R6. |

## Results

### Local build

Claude Code cloud container `vm`, Node v22.23.5, revision `5a61237`, working tree clean, 21 December 2026. `npm run --silent acceptance:usage` listed all 33 acceptance checks as `pass`. The container has no .NET SDK, so the repository suite failed only its 19 impact engine tests, the same 19 that fail on `main` there; CI, which has the SDK, runs them on the user-phase pull request.

Before the run, two defects were planted to prove the checks can fail, and both were reverted: removing the logging of consent warnings made B25 and B26 fail, and ignoring `allowUncoveredEvidence` in the source graph loader made B7 and Q4 fail.

The owner's approval of the executable tests, `test/acceptance/usage-projection.test.mjs` and `test/acceptance/usage-projection-deployed.mjs`, is asked for on the user-phase pull request.

### Deployed

`sync-catalog` is disabled, so `main` had no projection when this phase started. The first one is published by the hand-made generated-only pull request [#474](https://github.com/jamiemitchellconsultants/division-ontology/pull/474), as the runbook describes.

Before it merged, `read` ran on 21 December 2026 by Claude (automated) against the #474 branch at `2e72112`: R1–R7 and R9 passed, and R8 failed as expected, because the commit had no merged pull request yet. Against `main` at `9221b1d`, before any projection, R1–R5, R8 and R9 failed, which shows the checks can fail.

After #474 merged, `read` ran on 21 December 2026 from the Claude Code cloud container `vm`, by Claude (automated), against `jamiemitchellconsultants/division-ontology` at `main` = `cd2172a`: `PASS — 9 deployed checks (read)`.

| Step | Result | Evidence |
| --- | --- | --- |
| R1 | pass | `dist/usage.json` passes the version 1 format, with no sources |
| R2–R5 | pass | Catalog digest, namespace, sources and canonical bytes match |
| R6 | pass | `docs/usage-projection.md` has one valid example and no images |
| R7 | pass | Pages uploads only `site`; no workflow reads `usage.json` |
| R8 | pass | #474 changed only `dist/`, and `merge-policy` passed after a steward approval on `2e72112` (the check was rerun by hand, because `review-recheck` is disabled) |
| R9 | pass | A clone at `cd2172a` passes its own `check` |

### Behaviours

| Id | Local walkthrough | Local executable | Date | Walkthrough by | Deployed |
| --- | --- | --- | --- | --- | --- |
| B1 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R1, R4 |
| B2 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no source on main has consented |
| B3 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B4 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B5 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R4 |
| B6 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B7 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B8 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B9 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B10 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B11 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: main has no sources |
| B12 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no registration was made |
| B13 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no granted source |
| B14 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consent to withdraw |
| B15 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R1 (format allows no definition or content fields) |
| B16 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| B17 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R5 |
| B18 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R9 |
| B19 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R1, R6 |
| B20 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R2, R3 |
| B21 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R8 |
| B22 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no granted source |
| B23 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: main has no sources |
| B24 | Automated: pass | pass | 21 December 2026 | Claude (automated) | R7 |
| B25 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no consent setting on main |
| B26 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: no granted source |
| B27 | Automated: pass | pass | 21 December 2026 | Claude (automated) | Local only: main sets no usageKinds |

### Quality attributes

| Id | Kind of check | Local | Date | Run by | Deployed |
| --- | --- | --- | --- | --- | --- |
| Q1 | Executable, timed | pass | 21 December 2026 | Claude (automated) | Local only: measured in the cloud container, not a GitHub-hosted runner |
| Q2 | Executable | pass | 21 December 2026 | Claude (automated) | R5 |
| Q3 | Executable | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| Q4 | Executable | pass | 21 December 2026 | Claude (automated) | Local only: no consented source |
| Q5 | Executable | pass | 21 December 2026 | Claude (automated) | R9 |
| Q6 | Executable inspection | pass | 21 December 2026 | Claude (automated) | R6 |
