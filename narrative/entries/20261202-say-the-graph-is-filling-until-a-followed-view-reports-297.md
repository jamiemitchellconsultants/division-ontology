---
date: 2026-12-02
slug: say-the-graph-is-filling-until-a-followed-view-reports-297
title: "Say the graph is filling until a followed view reports (#297)"
summary: "- Treat a Covered stop as provisional after a Follow: say \"Filling in the graph…\" until the diagram reports the view it flew to. - Guarantee that report by having every fly arm the settle timer and force one report."
kind: product
status: accepted
sequence: 2026-12-02T18:25:51.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/300; merge commit 53bb1eac1ba3d2b6c91554d41221fcda43ac220c"
---

## Context

The status region is the reader's only signal that expansion is still running (B18), and the browser suite's waits rely on it. Right after a Follow, the scheduler's last Covered stop still described the previous view. So for about 650 ms the explorer said the visible area was loaded while the new view had not been checked yet. That made E19 fail intermittently, as if B19's Back were fetching.

## Decision

- Treat a Covered stop as provisional after a Follow: say "Filling in the graph…" until the diagram reports the view it flew to.
- Guarantee that report by having every fly arm the settle timer and force one report.
- Keep the scheduler unchanged: the stop still comes from the last report, and the explorer decides what to say about a view it knows is changing.
- Retrying or quarantining E19 was rejected, because it would also hide a real B19 regression.

## Consequences

- The status line is accurate across a Follow, and tests that wait for a stop message after a Follow now wait for the real one.
- One extra candidate report is sent after each fly, even when nothing changed. This is cheap and idempotent in the scheduler.
- Still undecided: a Follow's expansion can continue after a quick Back, depending on whether the settle fired before Back. Those reads belong to the Follow, so B19's "nothing is fetched" on Back holds. Whether Back should cancel a Follow's pending expansion is a question for the analyst.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:5975542baec7
