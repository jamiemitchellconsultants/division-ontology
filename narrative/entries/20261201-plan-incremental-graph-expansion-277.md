---
date: 2026-12-01
slug: plan-incremental-graph-expansion-277
title: "Plan incremental graph expansion (#277)"
summary: "Build progressive opening first, followed by viewport-driven expansion, fly navigation, acceptance measurements and label visibility. Use generation and draw-revision acknowledgements to prevent stale geometry from declaring coverage."
kind: product
status: accepted
sequence: 2026-12-01T18:34:50.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/295; merge commit 1da7a193ed4956caeb020231d9ca5f7fee87a666"
---

## Context

The architecture puts the expansion frontier in the browser. A developer needs to ship it in increments while preserving the current explorer and measuring the old navigation flow before the build merges. The existing regression harness already provides a busy-node fixture and verifies an exact Order Fulfilment snapshot.

## Decision

Build progressive opening first, followed by viewport-driven expansion, fly navigation, acceptance measurements and label visibility. Use generation and draw-revision acknowledgements to prevent stale geometry from declaring coverage. Keep the large measurement fixture in the acceptance harness, and build its traversable topology from published graph assertions. Compare both explorers on four fixed Order Fulfilment tasks, recording raw actions as well as non-negative excess clicks.

## Consequences

Each increment has its own build and review checkpoint. The build executor must capture an observed pre-feature baseline and measure the large graph on a pinned fixture. The plan retains the 1,500-node default soft cap, four-request ceiling and 500 ms input-response limit.

AI-Fingerprint: sha256:4a8ba6b6232e
