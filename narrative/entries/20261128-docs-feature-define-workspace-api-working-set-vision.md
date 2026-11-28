---
date: 2026-11-28
slug: docs-feature-define-workspace-api-working-set-vision
title: "docs(feature): define workspace API working-set vision"
summary: "Treat predictable resource use as a workspace outcome across those four workloads. Measure peak memory in the deployed API and measure the database cost of semantic search separately."
kind: product
status: accepted
sequence: 2026-11-28T21:24:51.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/251; merge commit 24a60ca09526460536ed726e00f9e0bcec7ecc10"
---

## Context

The impact preview heap check exceeded 1 GiB in the full local test process. The recorded result leaves deployed API peak memory unmeasured. Review also found that impact lead pagination happens after candidate construction, graph results can include complete contribution lists, and semantic search materializes eligible records before selecting the top hits.

## Decision

Treat predictable resource use as a workspace outcome across those four workloads. Measure peak memory in the deployed API and measure the database cost of semantic search separately. Use existing result order, path IDs, citation behaviour and exact search ranking as acceptance baselines.

## Consequences

The analyst can define the supported workload ranges, measurement scenarios and continuation behaviour from the accepted outcomes. The API budget must leave headroom below its current 1 GiB allocation. The 500-path limit remains the trace acceptance criterion, and larger trace export is tracked by #234.

AI-Fingerprint: sha256:65074ef184e6
