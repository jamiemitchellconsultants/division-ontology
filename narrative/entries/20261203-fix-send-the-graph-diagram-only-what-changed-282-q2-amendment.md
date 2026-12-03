---
date: 2026-12-03
slug: fix-send-the-graph-diagram-only-what-changed-282-q2-amendment
title: "fix: send the graph diagram only what changed (#282 Q2 amendment)"
summary: "- Send the diagram only what changed, instead of the whole graph on every change. Everything in an exploration is append-only, so no removal protocol is needed. - No behaviour, component or ADR changes."
kind: product
status: accepted
sequence: 2026-12-03T05:01:39.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/317; merge commit 211349982f633328af154f062ac10971224fa0d9"
---

## Context

Q2 failed only on the home lab, and the first suspect was network round trips to the deployed API, which #289's batch endpoint was meant to address. The browser measurement could not separate network time from main-thread work, so the cause had to be isolated before choosing a fix.

## Decision

- Send the diagram only what changed, instead of the whole graph on every change. Everything in an exploration is append-only, so no removal protocol is needed.
- No behaviour, component or ADR changes. Only the data passed from the exploration store to the diagram module changes.
- Rejected: building #289 for Q2. Latency did not raise the gap, and fewer, larger responses would lengthen each main-thread block. #289 stays a possible fill-time improvement.
- Rejected: raising the 500 ms limit under U12. The work was avoidable and grew with the graph.

## Consequences

- Per-change work in the browser is proportional to what changed, not to the loaded graph. Fill time to the cap fell by about two thirds.
- The diagram module now depends on the store being append-only within an exploration. A future change that removes nodes within an exploration must add removals to the update.
- The harness can now emulate a slower CPU or network and attribute long frames, which the deployed rerun can use.
- Still open: the deployed Q2 rerun on the home lab.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:b346d5311e34
