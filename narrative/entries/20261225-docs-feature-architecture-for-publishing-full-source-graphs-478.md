---
date: 2026-12-25
slug: docs-feature-architecture-for-publishing-full-source-graphs-478
title: "docs(feature): architecture for publishing full source graphs (#478)"
summary: "- [ADR 0065](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/publish-full-source-graphs/architect/docs/adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md): collect graphs and cited lines in a…"
kind: product
status: accepted
sequence: 2026-12-25T16:27:18.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/491; merge commit d3fe560dcf5f1b97f2ab25f56d074a9de3d1e000"
---

## Context

The behaviours ask for each source's full graph and the lines its claims cite to be in the division repository, and for workspace snapshots to be built from that repository alone. Today a snapshot needs a checkout of every source and carries each cited file whole. The runtime uses those files only to count lines, read cited lines by number, and read an exported page's title and address. The C4 command line shares the same loader and the same dependency (#477).

## Decision

- [ADR 0065](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/publish-full-source-graphs/architect/docs/adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md): collect graphs and cited lines in a new generated file, `dist/graphs.nq`, and leave `dist/combined.nq` unchanged. Rejected: adding graphs to `combined.nq`, and one file per source.
- [ADR 0066](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/publish-full-source-graphs/architect/docs/adr/0066-read-each-source-graph-once-while-its-checkout-is-open.md): read each graph once, from the same open checkout as the ontology, and share it with the usage projection. Content problems become status and never stop the build. Lines that C4 bindings cite are collected too.
- [ADR 0067](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/publish-full-source-graphs/architect/docs/adr/0067-build-snapshots-from-the-division-repository-alone.md): build snapshots from the division repository alone. Bundles carry a copy of each cited file with its uncited lines empty, so the bundle format and the runtime stay as they are. The C4 command line uses the same loader. Rejected: a new bundle role, which would need runtime changes, and keeping checkouts as a fallback.
- [ADR 0068](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/publish-full-source-graphs/architect/docs/adr/0068-retire-sources-by-a-list-in-sources-json.md): retire sources through a `retired` list in `sources.json`, which covers registered and granted sources under existing steward approval.

## Consequences

Deploying the workspace needs only a clone of the division repository, and no image, migration or infrastructure change. The approach was tried on two fixture divisions with the command-line impact engine: nine searches, traces and views gave identical results from whole files and from the emptied copies. The deployed workspace has not been tested with it yet. A division upgrades by merging the template change, letting one sync run, and then publishing a snapshot. Cited lines are now in the division repository as well as the signed-in workspace, which changes one consequence of ADR 0030. The C4 impact corpus has to be re-recorded once, because the catalog gains fields. C4 views and impact now accept graphs with evidence outside covered areas, and show it as a gap.
