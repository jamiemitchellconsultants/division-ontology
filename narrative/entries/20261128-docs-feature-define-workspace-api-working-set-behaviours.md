---
date: 2026-11-28
slug: docs-feature-define-workspace-api-working-set-behaviours
title: "docs(feature): define workspace API working-set behaviours"
summary: "Qualify the API at 20,000 nodes and 100,000 assertions with an 800 MiB peak per deployed instance. Compare impact results and exact semantic search with pinned baselines."
kind: product
status: accepted
sequence: 2026-11-28T21:36:44.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/253; merge commit 5c67c2e6779b0cf9623ee7ffbe01d75c78d6cc3f"
---

## Context

The vision calls for predictable resource use across impact assessment, graph contribution reads and semantic search. Local test-process heap measurements and existing page limits leave the deployed working set unmeasured.

## Decision

Qualify the API at 20,000 nodes and 100,000 assertions with an 800 MiB peak per deployed instance. Compare impact results and exact semantic search with pinned baselines. Return annotations and codifying contributions in 50-entry pages with their own continuations, scoped to the collection, snapshot and workspace journal position.

## Consequences

Architecture must account for cold and warm workloads, snapshot turnover, wide nodes and evidence growth. Database resource measurements establish a separate budget for semantic search. Graph path continuation and attached contribution continuation have independent acceptance scenarios.

AI-Fingerprint: sha256:7c487a28217d
