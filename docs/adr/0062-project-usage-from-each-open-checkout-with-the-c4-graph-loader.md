---
status: accepted
date: 2026-12-20
feature: 441
---

# 0062 — Project usage from each open checkout with the C4 graph loader

Feature: docs/features/usage-projection/

## Context

Records must come from the source graph at the commit the catalog pins (B2, B5), with every blob id and line range verified (B6), and a bad graph must not stop the catalog (B16, U4). Issue 39 decision 9 chose to reuse the C4 graph loader rather than wait for #197. Today the build clones each source at depth 1, reads its ontology, and deletes the checkout straight away (`resolveSource` in `src/sources.mjs`, `importOne` in `src/granted-sources.mjs`); nothing else can read the source afterwards. A granted source whose import fails, or whose access was removed, is carried at its last published commit from the committed `dist/` (ADR 0011), and cannot be read at all (B22, U8).

`loadSourceGraph` in `src/c4/graph.mjs` already reads `ontology.config.json` and the graph at a commit, checks every evidence file's blob id and line range, normalises role IRIs, and throws on any invalid graph, including evidence outside covered areas. The Ontology Kit's own checker refuses that last case too (`evidence-out-of-coverage` in `check-source-graph.mjs`).

## Decision

1. **One projector, called while the checkout is open.** A new `src/usage.mjs` exports `projectSourceUsage({ checkout, commit, consent })`, which returns one source entry without its identity fields. The CLI calls it for each registered source inside the existing `resolveSource` scope, and `importOne` calls it for each granted source before its checkout is cleaned up, adding the entry to the import outcome. No source is cloned twice.
2. **Consent first.** Without consent (ADR 0061) the projector returns `not-published` without reading the graph (B11).
3. **The C4 loader decides validity.** The projector reads `ontology.config.json` at the commit and calls `loadSourceGraph`. `status: 'unavailable'` from the loader becomes `unavailable`, with `graph-not-enabled` or `graph-absent`. A thrown loader error for a graph's content becomes `invalid` with `graph-invalid`, and the message goes only to the build log. The projector calls the loader with `allowUncoveredEvidence`, so evidence outside covered areas is not a reason to refuse a graph (B7, B16; amended by ADR 0064). A git or file system failure is an infrastructure failure and fails the build, as ADR 0011 rule 3 does for imports, so a temporary fault never replaces published state.
4. **Filtering.** From a valid graph the projector keeps direct assertions that touch a usage kind, and decision nodes (ADR 0060), and counts the rest. The projector checks coverage per evidence entry, drops each uncovered entry, and counts an assertion left with none under `leftOut.noCoveredEvidence`; the build log gives each source's count of dropped entries (B7; amended by ADR 0064).
5. **Line counts from the loader.** The loader already reads each evidence file once to verify its blob and line range. It returns each file's line count, computed by the Ontology Kit definition (ADR 0060), in `graph.lineCounts`, a map from path to count, beside the evidence entries rather than on them, because the impact engine receives evidence entries as they are (corrected by ADR 0064). C4 and impact callers ignore it.
6. **Stale carry from the committed projection.** Like the catalog, the build reads the committed `dist/usage.json` as an input. For a granted source the catalog carries as stale, the projector copies that source's previous entry unchanged and sets `stale: true`, if the previous entry exists and its `commit` equals the carried commit. Otherwise the source is listed `unavailable` with `source-not-readable`, stale and with no records (B22). A missing or unreadable committed projection counts as having no previous entries, so the first build after this feature needs no migration.
7. **Assembly.** The CLI collects every source entry, adds `id`, `origin`, `url`, `commit` and `stale`, computes the catalog's SHA-256 from the rendered `catalog.json`, sorts and serialises the projection (ADR 0060), and validates it against the version 1 format before writing or checking. A projection that fails its own validation is a builder bug and fails the build.

## Consequences

- Each source's graph is parsed once more per build. Q1 bounds the cost, measured by a test on a generated source graph of the reference size (10,000 nodes, 50,000 assertions).
- A graph with evidence outside covered areas is filtered rather than reported `invalid`, although the Ontology Kit's checker refuses it (B7, ADR 0064). C4 views and impact analysis still refuse it.
- Registered sources still fail the build when they cannot be read, as today. Only graph content becomes status.
- `verifyRefresh` already copies the base `dist/` into its build root (ADR 0011), so a fresh build can reproduce carried usage.

## Alternatives considered

- **A separate pass after the catalog build.** Cleaner separation, but every source would be cloned twice, and a granted source could change between the two clones.
- **A new, tolerant graph parser.** Could drop only the uncovered evidence, but would duplicate the loader's verification. ADR 0064 adds a tolerant option to the existing loader instead.
- **Fail the build on an invalid graph.** Consistent with ontologies, but one source's graph would stop the division publishing its catalog. Rejected in U4.
- **Drop a stale source's records.** Simpler, but inconsistent with how the catalog carries the same source's concepts (ADR 0011) and with B22.
