---
status: accepted
date: 2026-12-01
feature: 277
---

# 0048 — Measure graph expansion in the browser acceptance harness

Feature: docs/features/incremental-graph-expansion/

## Context

Acceptance must report time to first view and to expansion stopping (Q1), the longest unresponsive gesture (Q2), the cap and memory at the cap (Q10), coverage of the expansion area (Q9), layout stability (Q6) and false clicks against the door-to-door explorer (B15, Q5). The graph regression suite drives the explorer with Playwright but measures no timing, and the Order Fulfilment fixture is far too small to reach a 1,500-node cap (U16).

## Decision

Measure in the browser and report from the existing Playwright graph regression suite.

- **Browser hooks.** The diagram module exposes a read-only `window.__graphMetrics` with the performance marks for first view and expansion stopped, the longest input-to-frame gap during expansion, the loaded node count, the stop reason, and the positions of the first page of nodes. It is present in every build and holds only counts, timings, ids and positions.
- **Reference large fixture.** A deterministic generator in `deploy/workspace/graph-regression/` builds a published fixture with more than 1,500 nodes reachable from a known start, including busy hubs over 100 relationships and a disconnected region. It is loaded only into acceptance environments.
- **Coverage.** At expansion stop, the harness checks that no loaded node inside the expansion area is unexpanded (each is expanded, busy or failed), and reports the share of the three-by-three grid of view-sized cells that contain loaded nodes.
- **False clicks.** A task runner executes the fixed task set (Q5) and counts follows and Back presses beyond each task's shortest path. The door-to-door baseline is measured once against the last build before this feature, and its counts are recorded in the acceptance artefact; the explorer does not keep a one-hop mode.
- **Reporting.** Results are written as a JSON report alongside the run and summarised in the acceptance artefact. Nothing is a pass mark except reaching each target and the stated Q2 limit, which may be changed by any later phase without pushback (U12).

## Consequences

The measures come from the same runs that already exercise the explorer, on Mac, home lab and AWS. The browser carries a small, always-on metrics object. The baseline is a one-off measurement, so later changes to the task set need the baseline measured again against a pre-feature build. The large fixture must stay out of production snapshots.

## Alternatives considered

- **Keep a one-hop mode behind configuration for the baseline.** Allows repeat baselines, but keeps two explorer modes in code. Rejected.
- **Server-side timing only.** Misses drawing time and input responsiveness, which are what Q1 and Q2 are about. Rejected.
- **A separate performance tool such as Lighthouse.** Does not drive explorer tasks or read graph state. Rejected.
