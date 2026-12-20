# Usage projection implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task by task. Steps use checkbox (`- [ ]`) syntax for tracking. Read the detailed companion file for the increment you are building, in `docs/detailed-implementations/usage-projection/`. It holds the complete tests and code fragments.

**Goal:** Publish `dist/usage.json`, a closed, versioned UsageProjection of each consenting source's knowledge graph evidence, written by the division build, checked for freshness, carried for stale granted sources, and governed like the catalog, so that confluence-ontology-import#112 can convert it into catalog evidence. Amended 20 December (U17, ADR 0064): where the first plan refused, the projection now filters, reports or offers an option, and blocks only for data integrity, consent or security.

**Architecture:** One projector, `projectSourceUsage` in `src/usage.mjs`, runs inside each source's existing checkout scope (registered sources in `src/cli.mjs`, granted sources in `importOne`) and reuses `loadSourceGraph` from `src/c4/graph.mjs` (ADR 0062). Consent comes from `publishUsage` in `sources.json` or a granted source's `.division-usage.json` (ADR 0061), and consent problems go to the build log (ADR 0064). `src/usage-format.mjs` assembles, orders, validates and serialises the version 1 format of ADR 0060. `dist/usage.json` is a generated file for output, check, verify-refresh, merge policy, refresh policy and the refresh pull request body (ADR 0063).

**Tech Stack:** Node.js 20+ with the existing `n3` dependency and the Node test runner. No new dependency, service, workflow or schedule. No .NET change.

**Spec:** `docs/features/usage-projection/01-vision.md`, `02-behaviours.md`, `03-architecture.md`; ADRs 0060–0064; the handoffs on #441.

## Global constraints

- Never edit `dist/` by hand, and never stage it. `dist/catalog.json`, `dist/catalog.md` and `dist/combined.nq` must stay byte-identical for every input (Q5). `src/catalog.mjs` is not changed.
- `parseImportConfiguration`, `.division-ontology.json`, `loadSources` validation and the import status rows are not changed (ADR 0061).
- Only the JSON value `true` gives registered consent; `false` or no key is `consent-absent`; any other value is `consent-invalid`. The granted consent file is `.division-usage.json`, a regular file of at most 16384 bytes holding a JSON object with `schemaVersion` 1 and a boolean `publishUsage`, and optionally `divisions`, a list of namespaces matched exactly. Other keys are reported and ignored; anything else is `consent-invalid` (ADR 0064).
- Consent problems, unused keys, division mismatches, dropped uncovered evidence and kinds outside the kit schema go to the build log, never to the projection.
- The usage kinds are, by default, the kit IRIs `system`, `component`, `dependency`, `deployment-resource` and `decision` under `https://ontology-kit.dev/schema#`, exported as `USAGE_KINDS`. From I4, `usageKinds` in `division.json` replaces them for every source. Decision records never depend on the list.
- C4 views and impact analysis keep refusing evidence outside covered areas: only the projector loads with `allowUncoveredEvidence` (from I4).
- Statuses are exactly `available`, `unavailable`, `invalid` and `not-published`. Reason codes are exactly `consent-absent`, `consent-invalid`, `graph-not-enabled`, `graph-absent`, `source-not-readable` and `graph-invalid`, each only with its status in ADR 0060. No reason carries free text.
- Key order, value shapes and sort order are exactly ADR 0060's. Serialise with `JSON.stringify(value, null, 2) + '\n'`. Compare strings by Unicode code point, never with `localeCompare`.
- Line count is the Ontology Kit's: LF bytes, plus one when the file is non-empty and does not end in LF.
- A graph content failure becomes status; a git or file system failure is an `InfrastructureError` and fails the build (ADR 0062).
- The projection never contains a concept definition, file content, line text or loader message (B15). Loader messages go only to the build log.
- No file under `src/`, `scripts/` or `.github/` may contain the string `confluence-ontology-import` (the existing consumer-neutrality test).
- Each task is test first and ends in one focused commit and push, after a staged diff review (`git diff --cached`, `git diff --cached --check`). Run `npm test` after each task. Where `dotnet` is not installed locally, run `node --test test/*.test.mjs` and compare failures with the base branch: only the C4 and impact tests that need the .NET engine may fail, and CI runs the full suite.

## Increments

The walking skeleton comes first: a valid projection for every division, written, checked and governed as a generated file, with its format documented. There is no authentication, infrastructure or new pipeline to stand up; the skeleton is the existing build, CI and sync carrying the new file. Registered sources' usage follows, then granted sources and stale carry. Every increment leaves `npm run build` and `npm run check` passing and the sync able to merge.

| Increment | Behaviour ids | Quality attributes to respect | Tasks | Detailed plan | Reason for order |
| --- | --- | --- | --- | --- | --- |
| I1. Walking skeleton: an empty projection, governed as a generated file | B1, B5, B17, B18, B19, B20, B21, B24 | Q2, Q5, Q6 | 1–4 | `i1-skeleton.md` | Every later behaviour writes into this file through this format and plumbing. Sources are listed `not-published` until I2 reads consent, which is the correct default (B11's outcome, before B11's mechanism). |
| I2. Registered sources publish usage | B2, B3, B4, B6, B7, B8, B9, B10, B11, B12, B15, B16 | Q3, Q4, Q5, Q6 | 5–9 | `i2-registered-usage.md` | The core of the feature, on the simpler, steward-reviewed path. B9 and B10 (P2) live in the same projector function as B3 and B8 and cost one counter and one loop each. |
| I3. Granted sources, consent problems, withdrawal and stale carry | B13, B14, B22, B23, B25, B26 | Q1, Q3, Q6 | 10–13 | `i3-granted-and-stale.md` | Needs I2's projector. B25 and B26 change the consent readers Task 10 writes anyway, so they cost no rework. B23 is verified last, when every status can occur. |
| I4. Trusted-user relaxations | B27 | Q1, Q3, Q6 | 14–17 | `i4-trusted-user-relaxations.md` | Added with the 20 December amendment (U17, ADR 0064). Also revisits B7 and B16, delivered in I2 and amended since: uncovered evidence is filtered rather than refused. After I3 so that every source origin exists when the usage kinds and the tolerant loader reach it. |

Every behaviour id B1–B27 appears exactly once above. B7 and B16 are listed under I2, where they were first delivered; Task 14 in I4 changes them to their amended meaning.

## File map and interfaces

| File | Responsibility |
| --- | --- |
| `src/usage-format.mjs` (new) | Constants; `notPublished`, `assembleProjection`, `serializeProjection`, `validateProjection`, `renderUsage`. Pure; no file or git access. |
| `src/usage.mjs` (new) | `registeredConsent`, `parseGrantedConsent`, `readGrantedConsent`, `projectSourceUsage`, `readPublishedUsage`, `carryStaleUsage`; from I4, `KIT_KINDS` and `kindsOutsideKit`. |
| `src/c4/graph.mjs` (modify) | The loaded graph gains `lineCounts`, each evidence file's line count by path; the Turtle file is read outside the parse guard. From I4, the `allowUncoveredEvidence` option. |
| `src/c4/git.mjs` (modify) | Git output may exceed the 1 MiB default buffer; from I4, 1 GiB by default or `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB`, exported as `gitMaxBuffer`. |
| `src/division.mjs` (modify, I4) | `validateDivision` accepts an optional `usageKinds` list. |
| `src/output.mjs` (modify) | `writeOutputs` and `checkOutputs` handle every key of `outputs`. |
| `src/cli.mjs` (modify) | Projects registered sources, collects granted entries, renders `usage.json`. |
| `src/granted-sources.mjs` (modify) | `importOne` reads granted consent with the division's namespace and projects usage before cleanup. |
| `src/verify-refresh.mjs`, `src/merge-policy.mjs`, `src/refresh-policy.mjs`, `src/refresh-body.mjs` (modify) | `dist/usage.json` is generated; the body lists usage changes; new files are detected. |
| `docs/usage-projection.md` (new); `GOVERNANCE.md`, `README.md`, `AGENTS.md`, `docs/agents-start-here.md` (modify) | Format, consent and agent steps. |
| `test/fixtures/usage/source-graph.mjs` (new) | The files of a schema 2 source graph that exercises every usage rule; a throwaway git source; a reference-size graph. |
| `test/fixtures/onboarding/fixture-division.mjs` (modify) | `register(id, { publishUsage })`. |

Shared shapes:

- `Usage = { status, reason, leftOut: {inferred, noUsageKind, noCoveredEvidence} | null, nodes: Node[], records: Record[] }`.
- `UsageEntry = { id, origin: 'registered'|'granted', url, commit, stale: boolean, usage: Usage }`.
- `Consent = { ok: true, warnings? } | { ok: false, reason: 'consent-absent'|'consent-invalid', warnings? }`, where `warnings` is a non-empty `string[]` for the build log, present only when there is something to report.
- `Node = { iri, label, kind, denotes, designStatus }`; `Evidence = { path, startLine, endLine, blobId, lineCount, role }`.
- `Record = { type: 'assertion', id, subject, relationship, object, basis: 'direct', evidence } | { type: 'decision', id, evidence }`.

## Review focus

1. **A source with an invalid graph.** `npm run build` must succeed, list the source `invalid` with `graph-invalid`, and the loader message must appear only in the log (Task 7).
2. **A loader failure caused by git** (an unavailable commit). It must fail the build as an `InfrastructureError`, never become `invalid` (Task 7).
3. **A granted source whose `.division-ontology.json` is valid and whose `.division-usage.json` is malformed.** Its catalog import must be `current` and unchanged; only its usage is `not-published` with `consent-invalid` (Task 10).
4. **Ordering.** Sources, nodes, records and evidence written in a deliberately shuffled order must serialise identically (Task 1).
5. **The first sync after the feature.** `dist/usage.json` is untracked; `prepareRefreshBody` must still propose it (Task 3).
6. **Where the line count lives** (plan finding). ADR 0062 rule 5 puts `lineCount` on each loader evidence entry and says C4 and impact callers ignore it, but `src/c4/impact-input.mjs` passes those entries to the .NET impact engine unchanged, so the field would change the engine's input. The plan keeps the count beside the evidence, in `graph.lineCounts`, computed in the same place by the same rule (Task 5).
7. **Large graph files** (plan finding). The C4 git helper read git output with Node's default 1 MiB buffer, so a reference-size graph file could not be read, and the loader reported that git failure as invalid Turtle. Task 5 raises the buffer and reads the file outside the parse guard; the Q1 test in Task 13 depends on both. Task 16 raises the default to 1 GiB and adds an override (ADR 0064).
8. **Uncovered evidence** (ADR 0064). A graph with evidence outside covered areas is `available` in the projection, with that evidence dropped and counted, while C4 views still refuse it (Task 14).
9. **A granted consent file naming other divisions.** The source is `consent-absent` and its graph is not read; the build log says why (Tasks 10 and 11).
10. **Usage kinds.** A division's `usageKinds` reaches registered and granted sources alike, and a malformed list stops the build (Task 15).

---

## I1. Walking skeleton

### Task 1: Projection format, ordering and validation

**Files:** Create `src/usage-format.mjs`, `test/usage-format.test.mjs`.

**Interfaces:** Produces the constants `USAGE_FILE`, `USAGE_SCHEMA_VERSION`, `KIT`, `USAGE_KINDS`, `STATUSES`, `REASONS`, `ROLES`; `notPublished(reason)`; `assembleProjection({ namespace, catalogJson, sources })`; `serializeProjection(projection)`; `validateProjection(value) -> string[]`; `renderUsage({ namespace, catalogJson, sources })` (assemble, validate, throw on problems, serialise).

Tests: key order at every level; shuffled input serialises identically (B17, Q2); `catalog.sha256` is the SHA-256 of the catalog bytes (B20); an empty source list is valid (B1); every validator rule rejects one malformed field, an unknown field and a wrong version (B19); status and reason pairs.

Commit: `feat: define the usage projection format`

### Task 2: Build and check write `dist/usage.json`

**Files:** Modify `src/output.mjs`, `src/cli.mjs`; create `test/usage-cli.test.mjs`.

**Interfaces:** Consumes Task 1. `writeOutputs` and `checkOutputs` iterate `Object.keys(outputs)`. `runCli` adds `outputs['usage.json']` with every registered and granted source as `not-published`/`consent-absent`, identity fields from the catalog source (B5).

Tests: a division with no sources writes a valid projection (B1); a registered source is listed with its id, origin, url and full commit (B5); two builds are byte-identical (B17); `check` fails naming `usage.json` when the file is changed or removed (B18); the three catalog outputs are unchanged by the feature (Q5).

Commit: `feat: write and check dist/usage.json`

### Task 3: Treat `dist/usage.json` as generated in sync and merge policy

**Files:** Modify `src/verify-refresh.mjs`, `src/merge-policy.mjs`, `src/refresh-policy.mjs`, `src/refresh-body.mjs`; create `test/usage-governance.test.mjs`. The existing refresh, merge-policy and refresh-body tests pass unchanged.

**Interfaces:** `classifyRefresh` treats `dist/usage.json` as generated. `prepareRefreshBody` uses `git status --porcelain --untracked-files=all -- dist/`. `renderRefreshBody({ ..., usageChanges = [] })` adds a "Usage" table. New export `usageChanges(previousText, nextText) -> {id, before, after}[]`.

Tests: a refresh that changes only `dist/usage.json` is automatic (B21); mixing it with an authored file is refused; an untracked first projection is proposed; the body lists changed sources; the Pages workflow uploads only `site` and the workspace bundle never names `usage.json` (B24).

Commit: `feat: govern dist/usage.json as a generated catalog file`

### Task 4: Document the format

**Files:** Create `docs/usage-projection.md`; create `test/usage-docs.test.mjs`.

Tests: the document names every field, status and reason code; its example parses and passes `validateProjection` (B19, Q6).

Commit: `docs: document the usage projection format`

**I1 boundary:** stop, check that CI is green, and post the increment handoff.

---

## I2. Registered sources publish usage

### Task 5: Evidence line counts and large graph files in the C4 graph loader

**Files:** Modify `src/c4/graph.mjs`, `src/c4/git.mjs`; create `test/fixtures/usage/source-graph.mjs`, `test/usage-line-count.test.mjs`.

**Interfaces:** An available graph gains `lineCounts: Map<path, number>` (Ontology Kit definition); evidence entries are unchanged, so the impact engine's input is unchanged. The fixture produces `usageGraphFiles(options)`, `createGraphSource(files)`, `blobId(text)`, `kitLineCount(text)`, `G`, `KIT`, `SECRET_DEFINITION` and `SECRET_CONTENT`.

Tests: every evidence file's line count matches the kit definition, including a file without a final newline; a graph file over 1 MiB loads (Q1).

Commit: `feat: record evidence line counts in the graph loader`

### Task 6: Project a consenting source's graph

**Files:** Create `src/usage.mjs` (first part), `test/usage-projector.test.mjs`.

**Interfaces:** Produces `registeredConsent(source)` and `projectSourceUsage({ checkout, commit, consent, log })` for the not-published and available paths.

Tests: B2, B3, B4, B6, B7, B8, B9, B10, B11, B15 and Q3, Q4 on one fixture source.

Commit: `feat: project usage records from a source graph`

### Task 7: Unavailable, invalid and infrastructure failures

**Files:** Modify `src/usage.mjs`; create `test/usage-status.test.mjs`.

Tests: graph not enabled, absent, invalid Turtle, invalid `ontology.config.json` and blob mismatch give the right status and reason, log the message, and leak nothing (B16, B15); an unavailable commit throws `InfrastructureError`.

Commit: `feat: report unavailable and invalid source graphs`

### Task 8: Registered consent in the build

**Files:** Modify `src/cli.mjs`, `test/fixtures/onboarding/fixture-division.mjs`; create `test/usage-registered.test.mjs`.

Tests: without `publishUsage` the source is `not-published` and its graph is not read (B11); `publishUsage: true` publishes records (B2, B12); `publishUsage: "yes"` is `not-published` and the build succeeds; an invalid graph does not fail the build (B16); `sources.json` stays steward-governed (B12).

Commit: `feat: publish registered sources' usage with consent`

### Task 9: Document registered consent

**Files:** Modify `GOVERNANCE.md`, `README.md`, `AGENTS.md`, `docs/agents-start-here.md`, `docs/usage-projection.md`; create `test/usage-consent-docs.test.mjs`.

Commit: `docs: describe usage consent for registered sources`

**I2 boundary:** stop, check that CI is green, and post the increment handoff.

---

## I3. Granted sources, withdrawal and stale carry

### Task 10: Consent readers report problems; granted consent file

**Files:** Modify `src/usage.mjs` (`registeredConsent`, `parseGrantedConsent`, `readGrantedConsent`, consent warnings in `projectSourceUsage`), `src/granted-sources.mjs`, `test/usage-projector.test.mjs`, `test/usage-registered.test.mjs`; create `test/usage-granted-consent.test.mjs`.

Tests: B25 (registered non-boolean values are `consent-invalid` with a warning naming the type; every unclear granted file is `consent-invalid` with a warning that says why; unused keys keep the answer and are named; the build log line carries the source id); B26 (exact namespace match, empty list, a no stays a no); file rules (16 KiB, directory, symbolic link); review focus 3.

Commit: `feat: read granted usage consent and report consent problems`

### Task 11: Granted usage in the build, withdrawal and named divisions

**Files:** Modify `src/cli.mjs`; create `test/usage-granted.test.mjs`.

Tests: B11, B13, B14 and B26 through `createFixtureDivision`.

Commit: `feat: publish granted sources' usage`

### Task 12: Stale carry and distinguishable statuses

**Files:** Modify `src/usage.mjs` (`readPublishedUsage`, `carryStaleUsage`), `src/cli.mjs`; create `test/usage-stale.test.mjs`.

Tests: B22 (carried unchanged after access removal and after a failed import; `source-not-readable` without a matching previous entry; `check` reproduces it from the committed `dist/`) and B23 (all statuses in one projection).

Commit: `feat: carry stale granted sources' usage`

### Task 13: Build cost on a reference-size graph, and granted documentation

**Files:** Modify `test/fixtures/usage/source-graph.mjs` (`largeUsageGraphFiles`), `docs/usage-projection.md`, `GOVERNANCE.md`, `AGENTS.md`; create `test/usage-performance.test.mjs`.

Tests: Q1; documentation names `.division-usage.json`, that consent covers every division the repository is granted to unless it lists `divisions`, what the build log reports, and that git history keeps earlier projections (B13, B14, B25, B26).

Commit: `test: bound usage projection cost and document granted consent`

**I3 boundary:** stop, check that CI is green, and post the increment handoff.

---

## I4. Trusted-user relaxations

### Task 14: Filter evidence outside covered areas instead of refusing the graph

**Files:** Modify `src/c4/graph.mjs` (`allowUncoveredEvidence`), `src/usage.mjs`, `test/fixtures/usage/source-graph.mjs` (`a-vendored`), `test/usage-status.test.mjs`, `test/usage-registered.test.mjs`, `test/usage-stale.test.mjs`; create `test/usage-coverage.test.mjs`.

**Interfaces:** `loadSourceGraph({ checkout, commit, config, allowUncoveredEvidence = false })`.

Tests: the loader still refuses uncovered evidence by default (C4 unchanged); with the option it keeps and still verifies that evidence; the projection drops it, counts `noCoveredEvidence` and logs the count (B7, B16); a fully covered graph logs nothing. Tests that used uncovered evidence as their invalid graph use a graph file that is not Turtle instead.

Commit: `feat: filter uncovered usage evidence instead of refusing the graph`

### Task 15: Stewards choose the usage kinds

**Files:** Modify `src/division.mjs`, `src/usage.mjs` (`KIT_KINDS`, `kindsOutsideKit`, `usageKinds` option), `src/granted-sources.mjs`, `src/cli.mjs`; create `test/usage-kinds.test.mjs`.

Tests: B27 (validation and refusal of a malformed list; the projector includes, counts and keeps decision records by the division's kinds; the build passes the list to every source and notes a non-kit kind once; `division.json` stays steward-governed).

Commit: `feat: let stewards choose the usage kinds`

### Task 16: Size the git output buffer for large graphs

**Files:** Modify `src/c4/git.mjs`; create `test/usage-git-buffer.test.mjs`.

**Interfaces:** `GIT_MAX_BUFFER_ENV`, `GIT_MAX_BUFFER_DEFAULT_MB`, `gitMaxBuffer(env)`.

Tests: 1 GiB default, override, refusal of a malformed value; output beyond the buffer is an `InfrastructureError` naming the variable, never `invalid` (Q1, ADR 0062 rule 3).

Commit: `feat: size the git output buffer for large source graphs`

### Task 17: Document usage kinds, coverage filtering and large sources

**Files:** Modify `docs/usage-projection.md`, `GOVERNANCE.md`, `README.md`; create `test/usage-relaxation-docs.test.mjs`.

Commit: `docs: describe usage kinds, coverage filtering and large sources`

**I4 boundary:** stop, check that CI is green, tick the build criteria, open the build pull request and post the handoff to the user.
