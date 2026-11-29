---
date: 2026-11-29
slug: docs-feature-define-workspace-api-working-set-architecture
title: "docs(feature): define workspace API working-set architecture"
summary: "- Derive a versioned and indexed impact projection from verified bundles, with generation-pinned reads and byte-accounted caching."
kind: product
status: accepted
sequence: 2026-11-29T06:58:16.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/255; merge commit d99f70c732fd08a0d411b9aebf6b89e166412ad6"
---

## Context

The analyst phase set a peak API ceiling of 800 MiB and a release workload of 20,000 nodes and 100,000 assertions. The current snapshot package and high-degree trace can build more state than the returned results need. Graph traversal can repeat codifying contributions, and semantic search ranks wide rows in PostgreSQL.

## Decision

- Derive a versioned and indexed impact projection from verified bundles, with generation-pinned reads and byte-accounted caching. [ADR 0037](https://github.com/jamiemitchellconsultants/division-ontology/blob/3af7c9ab947c64fcc99e487835abac6e09232fb2/docs/adr/0037-store-impact-snapshots-as-an-indexed-projection.md)
- Read bounded windows through the shared .NET engine and preserve ordered paths, evidence and diagnostics. [ADR 0038](https://github.com/jamiemitchellconsultants/division-ontology/blob/3af7c9ab947c64fcc99e487835abac6e09232fb2/docs/adr/0038-read-impact-edges-and-evidence-in-bounded-windows.md)
- Page contributions independently of graph paths and send each codification collection once per traversal page. [ADR 0039](https://github.com/jamiemitchellconsultants/division-ontology/blob/3af7c9ab947c64fcc99e487835abac6e09232fb2/docs/adr/0039-page-contributions-independently-of-graph-paths.md)
- Score eligible semantic hits exactly and fetch full payloads for the selected hits. [ADR 0040](https://github.com/jamiemitchellconsultants/division-ontology/blob/3af7c9ab947c64fcc99e487835abac6e09232fb2/docs/adr/0040-rank-semantic-hits-before-fetching-result-bodies.md)
- Measure API and PostgreSQL working sets separately in deployed baseline and candidate runs. [ADR 0041](https://github.com/jamiemitchellconsultants/division-ontology/blob/3af7c9ab947c64fcc99e487835abac6e09232fb2/docs/adr/0041-qualify-api-and-database-working-sets-separately.md)

## Consequences

Publisher readiness and replay verification precede API cutover. The compatibility package supports rollback during the transition. The graph API contract and Web client roll out together, and acceptance covers both result parity and deployed resource measurements.

AI-Fingerprint: sha256:55163fc722b2
