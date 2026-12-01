---
date: 2026-12-01
slug: analyst-behaviours-amendment-incremental-graph-expansion
title: "[Analyst] Behaviours amendment: incremental graph expansion"
summary: "- B5 is retired for B18: the expansion area is covered when every loaded node inside it is expanded, busy or failed; empty patches can remain until the reader zooms out or pans."
kind: product
status: accepted
sequence: 2026-12-01T12:36:11.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/292; merge commit 61ca6e4a77bf9ba5ac1e485cec4c5ab26f51cba5"
---

## Context

Running feature-analyze on the architecture (PR #291) found that "the loaded graph covers the whole expansion area" (B5, Q4) could not be built or tested, because unloaded graph has no position and outward, never-moving placement leaves empty patches. It also found that Back cannot restore a viewport once a direction change, reload or save has released the loaded graph (B13), and that Q3's "at most 1,500" contradicted the soft cap the user chose at architect review.

## Decision

- B5 is retired for B18: the expansion area is covered when every loaded node inside it is expanded, busy or failed; empty patches can remain until the reader zooms out or pans.
- B13 is retired for B19: Back restores focus, viewport and selection within the same exploration; after a direction change, reload or save it restores focus and direction, restarts expansion, fits the view and says so.
- Q3 is retired for Q10: the cap is a soft target; in-flight pages complete in full.
- Q4 is retired for Q9: at stop no loaded node inside the area is unexpanded; the share of grid cells with loaded nodes is reported, not judged.
- B6 and B7 keep their ids with wording refined to "covered"; B7 expands nodes that come into the area.

## Consequences

PR #291's architecture traceability must move from B5, B13, Q3 and Q4 to B18, B19, Q10 and Q9; its mechanisms already match. Acceptance no longer has to infer where unloaded graph would be.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:035e1f9af2da
