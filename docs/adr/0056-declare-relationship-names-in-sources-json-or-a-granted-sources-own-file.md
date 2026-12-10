---
status: accepted
date: 2026-12-10
feature: 387
---

# 0056 — Declare relationship names in `sources.json`, or in a granted source's own file

Feature: docs/features/relationship-master-list/

## Context

A source's local relationship names resolve to entries only where the source has declared it (B5, B6). A registered source's declaration is reviewed with its registration, and a granted source's owner declares alone (B6, U18). The user chose to keep the granted declaration out of `.division-ontology.json` (U21). That file rejects unknown keys in every division a source is granted to, including divisions on older copies of the template. The catalog must not change (B4), and the list is enforced by its consumers, not by the sync (U9).

## Decision

The declaration has one shape wherever it appears:

```json
"relationshipNames": [ { "division": "<division namespace>", "namespace": "<N>" } ]
```

- **Registered source:** an optional `relationshipNames` field on its `sources.json` entry. `loadSources` ignores the field and never throws because of it, so the catalog build and the sync are unaffected by any declaration. The relationships check validates it with the list validator (ADR 0055). An invalid declaration fails the CI job and the merge policy at review time, before it can merge.
- **Granted source:** an optional file at the source repository's root, `.division-relationships.json`, containing `{ "schemaVersion": 1, "relationshipNames": [ … ] }`. It is never read by the catalog sync, and `parseImportConfiguration` is unchanged.
- **Reading.** The impact packager reads the declaration while it builds a snapshot. For a registered source it uses `sources.json` at the catalog commit. For a granted source it reads `.division-relationships.json` from the verified checkout at the source commit the catalog records. It keeps the entry whose `division` equals this division's namespace and passes its `namespace` into the impact input for that source (ADR 0057).
- **Validity.** `namespace` must be an HTTP IRI, and must not be the core namespace or another source's namespace (B6). An invalid declaration, whether a granted file or a registered entry that reached `main` some other way, is ignored for resolution, and the engine reports an `invalid-relationship-declaration` gap for that source. The source itself stays valid (B6). A missing file is not a gap.

## Consequences

- `dist/catalog.json`, the sync and import status are unchanged for every input, including an invalid declaration (B4, B6).
- A division on an older template ignores `.division-relationships.json` entirely (U21).
- A granted source's declaration takes effect at the source commit the catalog has already published, so it reaches the engine with the next catalog refresh that moves that source's commit.

## Alternatives considered

- **A key in `.division-ontology.json`.** It would mark the source invalid in older divisions. Rejected by the user (U21).
- **A declaration inside the kit's source graph.** The kit's graph cannot name the division, and changing the kit is out of scope. Rejected (U7).
- **Record the declaration in the catalog.** That would change `dist/catalog.json`. Rejected (B4).
- **Validate registered declarations in `loadSources`.** The catalog build and the sync share `loadSources`, so an invalid declaration would fail every build, not just the review. Rejected (B6).
