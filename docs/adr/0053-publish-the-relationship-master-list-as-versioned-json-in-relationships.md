---
status: accepted
date: 2026-12-10
feature: 387
supersedes: [0032]
---

# 0053 — Publish the relationship master list as versioned JSON in `relationships/`

Feature: docs/features/relationship-master-list/

## Context

Consumers read the list at a commit through the GitHub contents API from a documented location (B1). The format is documented and versioned (B2), and the first reader built by the impact assessment feature keeps working (Q4). `dist/catalog.json` must not change (B4), and the test list is published apart from the real list (B21, B22). ADR 0032 already placed the list at `relationships/master-list.json`, pinned to the catalog commit, with an engine that relied only on `schemaVersion`, `iri` and `impact`. That reliance no longer holds, because resolution (B5) and retirement (B20) need more fields. So 0032 is superseded, and everything in it that still stands is restated here.

## Decision

The real list stays at `relationships/master-list.json`, and the test list is `relationships/test-list.json`. Both are authored, steward-reviewed JSON. Neither is generated, neither is in `dist/`, and neither ever appears in `dist/catalog.json`.

The format is `schemaVersion` 1, extended with optional and new fields that a version 1 reader may ignore:

```json
{
  "schemaVersion": 1,
  "relationships": [
    {
      "name": "contains",
      "iri": "<division namespace>contains",
      "definition": "…",
      "impact": "subject-to-object",
      "status": "current",
      "alternativeIris": ["https://ontology-kit.dev/schema#contains"]
    },
    {
      "name": "…", "iri": "…", "definition": "…", "impact": "none",
      "status": "retired", "replacedBy": "<current entry name>", "retirementReason": "…"
    }
  ]
}
```

- `impact` keeps ADR 0032's name and its four values.
- `alternativeIris`, `replacedBy` and `retirementReason` are optional.
- Entries keep the order in which they were added; the check does not enforce any order.
- `schemaVersion` increases only when a field is removed or renamed, or a value's meaning changes. `docs/relationships.md` records each version (B2).

**Still standing from 0032:**

- The list is read at the catalog commit, so a snapshot pins it with no separate commit to track.
- Its identity is the catalog commit and the SHA-256 of the file's bytes, or `none` when the file is absent.
- A file that is present but invalid fails packaging.
- With no file, `generalise-impact-assessment#B9` applies.

The engine never reads `relationships/test-list.json` (B22).

## Consequences

- The existing reader in `src/c4/master-list.mjs`, and the .NET `MasterList`, read every list this feature publishes (Q4). Readers that ignore the new fields simply treat alternative IRIs and declared names as unlisted.
- Consumers outside this repository fetch `relationships/master-list.json?ref=<commit>`. That path is now a published contract, and a division that moves it updates `docs/relationships.md` in the same pull request (B27).
- Test entries use names that start with `example-`, so they never collide with a real entry (B21).

## Alternatives considered

- **Put the list in `dist/` beside `catalog.json`.** `dist/` is generated and hand edits are forbidden, but the list is authored and reviewed. It would also invite readers to treat it as part of the catalog. Rejected.
- **Express the list as RDF in `core/ontology.ttl`.** Consumers would need an RDF parser to read a flat list. Rejected because it changes the core vocabulary's shape and ADR 0032's reader.
- **Start a new format version 2.** Nothing is removed or reinterpreted, so a new version would only break the existing reader. Rejected.
