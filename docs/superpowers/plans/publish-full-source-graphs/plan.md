# Publish full source graphs implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task by task. Steps use checkbox (`- [ ]`) syntax for tracking. Read the detailed companion file for the increment you are building, in `docs/detailed-implementations/publish-full-source-graphs/`. It holds the complete tests and code.

**Goal:** Collect every source's knowledge graph, with the lines it cites, into a new generated file, `dist/graphs.nq`, so that questions, workspace snapshots and the C4 command line need only the division repository, and knowledge outlasts its source.

**Architecture:** While each source checkout is open, `src/collected-graphs.mjs` loads its graph once and returns its exact statements, cited lines and status. `src/collected-graph-format.mjs` alone knows the named graphs of `dist/graphs.nq`. `loadSnapshot` rebuilds the in-memory graph from that file, and the bundle writers put a line-preserving extract where they used to put each cited file. The workspace runtime does not change. ADRs 0065 to 0068 hold the decisions.

**Tech stack:** Node.js 24, as `package.json` requires, with the existing `n3` 2.7.12 and the Node test runner. One new development dependency, `oxigraph` 0.5.14 (MIT or Apache-2.0), an embedded SPARQL engine used only by tests. No runtime dependency, service, workflow, migration or image change.

**Spec:** `docs/features/publish-full-source-graphs/01-vision.md`, `02-behaviours.md`, `03-architecture.md`; ADRs 0065–0068; the handoffs on #478.

## Global constraints

- Never edit `dist/` by hand, and never stage it. Authored changes and generated `dist/` changes go in separate pull requests.
- `dist/combined.nq` stays byte-identical for the same inputs, and `dist/usage.json` keeps its format and records apart from the catalog digest (Q3).
- Named graphs are exactly `urn:division-ontology:source-graph:<encoded id>:<commit>` and `urn:division-ontology:cited:<encoded id>:<commit>`. Division terms are exactly those of ADR 0065, under `urn:division-ontology:term:`. Only `src/collected-graph-format.mjs` spells them.
- Statuses are exactly `available`, `unavailable` and `invalid`. Reason codes are exactly `graph-not-enabled`, `graph-absent`, `graph-not-collected` (unavailable) and `graph-invalid` (invalid).
- A problem with a source's content becomes a status. A git or file system failure is an `InfrastructureError` and fails the build (ADR 0066).
- Only cited lines are collected, never the rest of a file. Text is copied exactly, including carriage returns.
- Nothing under `runtime/` changes except one recorded digest in a test (Task 9).
- `test/impact-corpus/expected` changes once, in Task 9, in its own commit that names B37. In Task 12 only the exported bundles change. Any other difference in the corpus is a defect to fix, not a diff to commit.
- Compare strings by Unicode code point, never with `localeCompare`.
- Each task is test first and ends in one focused commit and push, after a staged diff review (`git diff --cached`, `git diff --cached --check`). Each task runs only the tests its steps name. `npm test` runs once, at the end of each increment, and must pass there. **From Task 5 until Task 9 the impact corpus tests are expected to fail**, because the fixture divisions' commits change: `walkthrough` from Task 5, all five from Task 8.
- The increments are built one after the other in one run, as the user asked on 25 December 2026. Each still ends with a passing `npm test` and a handoff, so the work can stop safely between them.

## Increments

This feature has no authentication, infrastructure or pipeline to stand up. The existing build, CI and sync already are the walking skeleton, so the first increment is the first one that delivers something. Every increment leaves the build, the check, the sync and the workspace working.

| Increment | Behaviour ids | Quality attributes to respect | Tasks | Detailed plan | Reason for order |
| --- | --- | --- | --- | --- | --- |
| I1. Collect and publish source graphs | B1, B2, B3, B4, B5, B9, B10, B17, B18, B19 | Q1, Q3 | 1–9 | `i1-collect-and-publish.md` | Everything else reads this file. B17 is here because, without the carry, the first stale source after this increment would lose its graph. All fixture commits change here, once. |
| I2. Snapshots from the division repository | B11, B12, B13, B14 | Q2 | 10–12 | `i2-snapshots.md` | The highest risk, so it comes as soon as its input exists. The corpus recorded in I1 must then stay byte-identical, which is the main proof of B12. |
| I3. Retire a source | B15 | Q3 | 13 | `i3-retire.md` | Needs the carry from I1 and the gap list from I2. |
| I4. Questions from a clone alone | B6, B7, B8, B16 | Q1, Q2 | 14–15 | `i4-questions.md` | B16 needs retirement and snapshots. B8 is P2, but its document holds the queries that B6 and B7 test, so it cannot come later. |

Every behaviour id B1–B19 appears exactly once above.

## File map and interfaces

| File | Responsibility |
| --- | --- |
| `src/collected-graph-format.mjs` (new) | `GRAPHS_FILE`, `TERM`, `GRAPH_REASONS`, `NOT_COLLECTED`; `graphNames`, `labelBlankNodes`, `citedStatements`, `renderGraphs`, `parseGraphs`, `collectedStatements`, `readCited`. |
| `src/collected-graphs.mjs` (new) | `collectSourceGraph`, `pageHeader`, `readBindingEvidence`. |
| `src/c4/graph.mjs` (modify) | `loadSourceGraph` splits into `pinnedReader`, `loadSourceGraph` and `interpretSourceGraph`; `kitLineCount`; from I2, the `evidence-uncovered` gap; from I3, the `source-retired` gap. |
| `src/cli.mjs`, `src/granted-sources.mjs`, `src/import-status.mjs`, `src/catalog.mjs`, `src/output.mjs`, `src/usage.mjs` (modify) | Collect beside each ontology read, publish, carry, and show the status. |
| `src/verify-refresh.mjs` (modify) | `c4/` is a build input. |
| `src/c4/snapshot.mjs`, `src/c4/registry.mjs`, `src/workspace/bundle.mjs`, `src/c4/impact-bundle.mjs` (modify, I2) | Read the division repository only. |
| `src/c4/extract.mjs`, `src/c4/inspected.mjs` (new, I2) | `citedExtract(source, path)`; `readInspectedFiles({ snapshot, checkouts, wanted })`. |
| `src/workspace/publish.mjs`, `bundle-cli.mjs`, `seed-fixture.mjs`, `src/c4/cli.mjs` (modify, I2) | Commands without source checkouts. |
| `src/sources.mjs` (modify, I3) | `loadRetired(manifestPath) -> Set<string>`. |
| `docs/source-graphs.md` (new); `README.md`, `GOVERNANCE.md`, `AGENTS.md`, `docs/agents-start-here.md`, C4 runbook (modify) | Written in the increment whose behaviour they describe. |

Shared shapes:

- `State = { status, reason: { code, detail } | null }`, written as `graph` on each catalog source, beside `retired: boolean`.
- `Collected = { state: State, graph: object | null, statements: Quad[], cited: Quad[] }`, returned by `collectSourceGraph({ id, origin, checkout, commit, bindingEvidence, log })`. Carried sources have the same shape without `graph`.
- `Cited = { evidenceSelectors, relationshipNames, files: Map<path, { blobId, lineCount, pageHeader }>, evidence: Map<iri, { citedText, coverageStatus }>, bindings: { path, startLine, endLine, blobId, citedText }[] }`.
- `fileAt(path) -> { blobId, lineCount } | null | undefined`: how `interpretSourceGraph` checks a citation, from the whole file when collecting and from `Cited.files` when building a snapshot.
- A snapshot source is `{ id, commit, retired, url, config, relationshipNames, cited, graphState }`. It has no `checkout`.

## Review focus

Items 1 to 6 and 10 were found by trying the design before writing this plan.

1. **The stored schema 1 assessment pins a division commit.** Re-recording the corpus breaks pilot step 15 with `snapshot mismatch` until that record's identities are replaced, and `SchemaOneDigestTests` holds its digest. Task 9 has the steps, and computes the digest independently of the engine.
2. **The workspace drops unknown gap fields.** `CoverageGap` has fixed fields and the page shows only the code and the reason. The reason of an `evidence-uncovered` gap must therefore name the file, lines and area status (Task 10).
3. **Impact assessment's B29 and Q7 said cited page text never reaches `dist/`.** B2 of this feature changes that for `dist/graphs.nq` only (ADR 0065). The publication test now proves the text is in that file and in no other (Task 5). Unauthenticated API responses still never carry it.
4. **An inspected file always needs its source's checkout.** The engine checks the blob id of the whole file, so `--supplement` needs `--checkout` for that one source even when a claim cites the same file (Task 10). This is slightly wider than ADR 0067's wording, and is parked as #494.
5. **SPARQL scoping.** `?shared` is not visible inside a `UNION` branch that only binds it, so that form silently returns every source that denotes anything. Queries 5 and 6 use a filter, and the tests require that Accounting is absent (Task 15).
6. **A binding whose evidence is in a source without a graph.** Its lines are still collected, in a cited graph on its own, so that B12 holds for it (Task 4).
7. **Text edges.** CRLF files, a file with no final newline, cited front matter, a page without a title or address, and unusual characters must survive the round trip (Tasks 3, 4 and 10).
8. **Usage consent of a retired source.** A steward who removes `publishUsage` from a retired registered source still withdraws its usage. Its records otherwise stay as they were (Task 13).
9. **A repository that is gone.** Validating `sources.json` must not resolve a retired source's URL (Task 13).
10. **The workspace browser check is already broken on `main`.** `deploy/workspace/verify-browser.mjs:208` reads `entity.annotations`, which the API no longer returns, so `smoke.sh` stops there with or without this feature. It is parked as #493. Task 12 says what must pass before that line.

---

## I1. Collect and publish source graphs

### Task 1: Record the earlier release's snapshot

**Files:** Create `test/fixtures/before-source-graphs/{record,content}.mjs` and `demo.json.gz`.

**Interfaces:** Produces `snapshotContent(bundle)` (sources, projection, impact input and cited text, without the division commit and catalog digest) and `publishedUsage({ divisionRoot, checkouts })`.

This must be the first task. The recording is evidence only while the code still builds snapshots from checkouts, and it is never re-run.

Commit: `test: record what a snapshot held before source graphs were collected`

### Task 2: Interpret a graph apart from reading its checkout

**Files:** Modify `src/c4/graph.mjs`; create `test/collected-graph-loader.test.mjs`.

**Interfaces:** Produces `kitLineCount(text)`, `pinnedReader(checkout, commit) -> (path) => { text, blobId, lineCount } | null`, `interpretSourceGraph({ quads, evidenceSelectors, fileAt, allowUncoveredEvidence })`. `loadSourceGraph` also returns `files: { file, quads }[]`.

Tests: interpreting the statements alone equals loading from the checkout; a mismatched file record is refused; conflicting coverage is refused. Every existing graph test passes unchanged.

Commit: `refactor: interpret a source graph apart from reading its checkout`

### Task 3: The collected graph format

**Files:** Create `src/collected-graph-format.mjs`, `test/collected-graph-format.test.mjs`; modify `src/output.mjs` (export `nquads`).

Tests: B2 (byte-for-byte round trip), B4 (division terms only), B9 (repeatable blank node labels, order independence, carrying keeps the bytes).

Commit: `feat: define the collected graph format`

### Task 4: Collect one source

**Files:** Create `src/collected-graphs.mjs`, `test/collected-graphs.test.mjs`.

**Interfaces:** Consumes Tasks 2 and 3. Produces `collectSourceGraph`, `pageHeader(path, text)`, `readBindingEvidence(root, log)`.

Tests: B1, B2, B3, B5, B18, the collection half of B12, Q1.

Commit: `feat: collect a source graph and its cited lines from an open checkout`

### Task 5: Publish graphs with the catalog

**Files:** Modify `src/cli.mjs`, `src/granted-sources.mjs`, `src/import-status.mjs`, `src/catalog.mjs`, `src/output.mjs`, `src/usage.mjs`; create `test/collected-graphs-build.test.mjs`, `test/fixtures/usage/project.mjs`; adapt the usage tests, `test/impact-publication.test.mjs` and `test/acceptance/usage-projection.test.mjs`.

**Interfaces:** `projectSourceUsage({ collected, consent, log, usageKinds })` replaces `checkout` and `commit`. `importGrantedSources` takes `bindingEvidence` and its outcomes gain `graph`. `readPublishedState` returns `graph` for each source.

Tests: B1, B4, B5, B9, B17, B18, B19; Q3 against the Task 1 recording.

Commit: `feat: publish source graphs with the catalog`

### Task 6: Verify graphs in catalog refreshes

**Files:** Modify `src/verify-refresh.mjs`; create `test/collected-graphs-refresh.test.mjs`.

Tests: B10 (a graph change with binding lines verifies and merges without a steward; a tampered file is refused).

Commit: `feat: verify collected graphs in catalog refreshes`

### Task 7: Document the file and what registering publishes

**Files:** Create `docs/source-graphs.md`, `test/source-graph-docs.test.mjs`; modify `README.md`, `GOVERNANCE.md`, `AGENTS.md`, `docs/agents-start-here.md`.

The consent wording ships in the same increment that starts publishing graphs.

Commit: `docs: say where source graphs are and what registering publishes`

### Task 8: Fixture divisions publish collected graphs

**Files:** Create `test/fixtures/collected.mjs`, `test/impact-corpus/compare.mjs`, `test/collected-graphs-nothing-lost.test.mjs`; modify the pilot, confluence, meaning and paging fixtures.

**Interfaces:** Produces `publishCollected(divisionRoot, checkouts)` and `compare.mjs <revision> [--rewrite <file>]`, which exits 0 only when every corpus file differs from the revision in nothing but identities.

Tests: Q1 for every fixture source, reading each source with git and `n3` alone.

Commit: `test: publish collected graphs in the impact fixtures`

### Task 9: Re-record the impact corpus once

**Files:** `test/impact-corpus/` and the digest in `runtime/RuntimeKnowledge.Tests/Impact/SchemaOneDigestTests.cs`.

Proof: `compare.mjs HEAD` reports no problem; the corpus tests and the .NET conformance tests pass.

Commit: `test: re-record the impact corpus for the new catalog fields (B37)`

**I1 boundary:** run `npm test`, post the increment handoff, and go on to I2.

---

## I2. Snapshots from the division repository

### Task 10: Build snapshots from the division repository alone

**Files:** Modify `src/c4/snapshot.mjs`, `src/c4/registry.mjs`, `src/c4/graph.mjs`, `src/c4/impact-bundle.mjs`, `src/c4/cli.mjs`, `src/workspace/bundle.mjs`; create `src/c4/extract.mjs`, `src/c4/inspected.mjs`, `test/snapshot-from-division.test.mjs`; adapt the C4, impact, bundle and relationship tests.

**Interfaces:** `loadSnapshot({ divisionRoot, catalogCommit })`, `buildBundle({ divisionRoot, catalogCommit, registryCommit })`. `buildImpactBundle`'s `extraFiles` are `{ sourceId, path, bytes }`. `allowUncoveredEvidence` goes: uncovered evidence is always kept, and reported.

Tests: B11 and B12 (the demo snapshot, with every source deleted, equals the Task 1 recording), extracts, B13, B14, refusal of an earlier commit and of a hand-edited graph. The corpus stays byte-identical.

Commit: `feat: build snapshots from the division repository alone`

### Task 11: Publish from a clone

**Files:** Modify `src/workspace/publish.mjs`, `src/workspace/bundle-cli.mjs`, `src/workspace/seed-fixture.mjs`, `deploy/workspace/graph-regression/seed-large-graph-fixture.mjs`, `README.md`, `docs/source-graphs.md`, the C4 runbook, `test/workspace-publish.test.mjs`, `test/source-graph-docs.test.mjs`.

Tests: `--checkout` is refused by the workspace commands; the README asks for no checkout.

Commit: `feat: publish a workspace from a clone of the division repository`

### Task 12: Export the corpus bundles again and check a running workspace

**Files:** `test/impact-corpus/objects/` and the `manifest` ids in `steps.json`; create `deploy/workspace/verify-source-gaps.mjs` and `deploy/workspace/local/verify-source-gaps.sh`.

Proof: no expected output changes; .NET conformance passes on the new bundles; a running local workspace activates a snapshot built this way, and its page shows the new gaps (B13, B14).

Commit: `test: export the impact corpus bundles with cited extracts`

**I2 boundary:** run `npm test`, post the increment handoff, and go on to I3.

---

## I3. Retire a source

### Task 13: The retired list

**Files:** Modify `src/sources.mjs`, `src/import-status.mjs`, `src/cli.mjs`, `src/c4/graph.mjs`, `src/c4/snapshot.mjs`, `GOVERNANCE.md`, `docs/source-graphs.md`; create `test/retired-sources.test.mjs`; extend `test/fixtures/onboarding/fixture-division.mjs`, `test/import-status-reasons.test.mjs`, `test/source-graph-docs.test.mjs`.

**Interfaces:** `loadRetired(manifestPath) -> Set<string>`; `readPublishedState(root, wanted)` takes a predicate, by default granted sources; import status gains `retired`.

Tests: B15 for a registered and a granted source, readable or gone; un-retiring; each refusal; steward approval for the list and none for the catalog change that follows; the workspace gap; usage consent withdrawal.

Commit: `feat: retire sources and keep what they published`

**I3 boundary:** run `npm test`, post the increment handoff, and go on to I4.

---

## I4. Questions from a clone alone

### Task 14: Linked representative sources

**Files:** Modify `test/fixtures/representative/{demo-profile,setup}.mjs`; create `test/fixtures/isolated.mjs`.

**Interfaces:** Profile `linked`; `ORDER_NODES`, `LINKED_ORDERS`; `withoutNetwork(run)`. The `standard` and `demo` profiles stay byte-identical, which the corpus and the Task 1 recording prove.

Commit: `test: add linked representative sources`

### Task 15: Six documented questions

**Files:** Modify `docs/source-graphs.md`, `package.json`, `package-lock.json`; create `test/source-graph-questions.test.mjs`.

Tests: B6, B7, B8, B16 and Q2. The queries are read from the document, so the document is what is tested. The answers are checked, Warehouse is retired and deleted, and they are checked again with every source gone and the network blocked.

Commit: `docs: answer six questions about source graphs from a clone`

**I4 boundary:** run `npm test` and the four acceptance suites, tick the build criteria, open the build pull request, which closes #483 and #477, and post the handoff to the user.
