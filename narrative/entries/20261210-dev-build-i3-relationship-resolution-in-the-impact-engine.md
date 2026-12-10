---
date: 2026-12-10
slug: dev-build-i3-relationship-resolution-in-the-impact-engine
title: "[Dev] Build I3: relationship resolution in the impact engine"
summary: "- `src/relationships.mjs` validates `relationshipNames` declarations: a list of `{division, namespace}` with HTTP IRIs, each division at most once, and no namespace that is the core's or another source's."
kind: product
status: accepted
sequence: 2026-12-10T13:50:31.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/408; merge commit 784929f35b40b2924e19b43d09939da83e26fca2"
---

## Context

I1 (#404) and I2 (#406) published the relationship lists and their review route, but the impact engine still matched a claim's relationship only by the list entry's IRI. Claims written with the ontology kit's IRIs, or with a source's own namespace followed by the division's names, were all unlisted. ADRs 0056 and 0057 decided where sources declare their names and how the engine resolves them.

## Decision

- `src/relationships.mjs` validates `relationshipNames` declarations: a list of `{division, namespace}` with HTTP IRIs, each division at most once, and no namespace that is the core's or another source's. The relationships check validates registered declarations in `sources.json`. A granted source declares them in its own `.division-relationships.json`. `loadSources` is unchanged, so the build and sync ignore them.
- The impact snapshot reads `division.json` at the catalog commit and gives each source either `relationshipNamespace` or `relationshipDeclaration: "invalid"`. Both keys are left out when they don't apply, so existing impact inputs and corpus baselines stay byte-identical. Packaging uses `validateForPackaging`, and only `relationships/master-list.json` is packaged, never the test list (B22).
- The .NET `MasterList.Resolve` resolves by entry IRI, then alternative IRI, then exact, case-sensitive name under the source's declared namespace. The in-memory trace and the windowed trace use the same order: the windowed one reads new `relationship` and `relationship-name` projection rows, and falls back to legacy `direction` rows for models stored before this feature, so no migration is needed. An invalid declaration is one `invalid-relationship-declaration` model gap per source, in both gap paths.
- A regression test proves that lists and declarations, even malformed ones, never change `dist/` (B4). `docs/relationships.md` documents resolution and declarations.

## Consequences

Kit-based and namespace-based claims now trace through the division's list when stewards have reviewed an alternative IRI or a source has declared its namespace. Nothing changes for divisions without a list or declarations. CI runs only the `OpenApi` .NET category, so the impact-engine tests were run locally: 1,177 of 1,177 passed against a disposable Docker Postgres.
