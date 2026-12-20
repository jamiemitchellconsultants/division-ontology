---
date: 2026-12-20
slug: architecture-usage-projection-441
title: "Architecture: usage projection (#441)"
summary: "[ADR 0060](docs/adr/0060-publish-usage-as-a-closed-versioned-dist-usage-json.md): `dist/usage.json`, closed, `schemaVersion` 1, with the division namespace, the catalog's SHA-256, and per source its identity, commit, status with a closed…"
kind: product
status: accepted
sequence: 2026-12-20T17:42:52.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/452; merge commit 59212c3cfda56013300b119e50b05b939e19f358"
---

## Context

Feature #441's behaviours (merged in #450) fix what the usage projection must do; the converter in confluence-ontology-import#112 cannot start its own architecture until the projection's format is a settled contract. The build deletes each source checkout as soon as it has read the ontology, granted sources can be carried stale without being readable, the C4 loader already verifies source graphs, and four places in the code hard-code the list of generated files.

## Decision

[ADR 0060](docs/adr/0060-publish-usage-as-a-closed-versioned-dist-usage-json.md): `dist/usage.json`, closed, `schemaVersion` 1, with the division namespace, the catalog's SHA-256, and per source its identity, commit, status with a closed reason code, stale flag, left-out counts, a node table and assertion or decision records whose evidence carries path, line range, verified blob id, Ontology Kit line count and role, in a fixed order. [ADR 0061](docs/adr/0061-record-usage-consent-in-sources-json-or-a-granted-sources-own-file.md): consent is `publishUsage: true` in `sources.json` for a registered source and a separate `.division-usage.json` for a granted one. [ADR 0062](docs/adr/0062-project-usage-from-each-open-checkout-with-the-c4-graph-loader.md): one projector runs inside each source's existing checkout scope, reuses `loadSourceGraph` (which gains a line count per evidence entry), turns graph content failures into status and infrastructure failures into build failures, and carries stale granted sources from the committed projection. [ADR 0063](docs/adr/0063-treat-dist-usage-json-as-a-generated-catalog-file.md): `dist/usage.json` is a generated catalog file for check, sync and merge policy. Rejected: a second clone pass, a tolerant parser, failing the build on a bad graph, a key in `.division-ontology.json`, and steward approval of every projection change.

## Consequences

Confluence-ontology-import#112 can design its reader against ADR 0060; any later field change is a coordinated version bump, because readers are closed. Usage adds one graph parse per opted-in source to each build, bounded by Q1. A graph that fails the Ontology Kit's own coverage rule publishes no usage at all, and `leftOut.noCoveredEvidence` stays zero until a kit relaxes that rule. A granted owner's consent covers every division the repository is granted to, and takes effect with the next sync that reads the source.
