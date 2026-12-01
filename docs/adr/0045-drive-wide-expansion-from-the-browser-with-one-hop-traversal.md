---
status: accepted
date: 2026-12-01
feature: 277
---

# 0045 — Drive wide expansion from the browser with one-hop traversal

Feature: docs/features/incremental-graph-expansion/

## Context

The explorer must keep expanding, nearest hops first, until the expansion area is covered, the reachable graph is exhausted or the loaded-graph cap is reached, and resume when the reader zooms out or pans (B2, B6, B7, B18, B10). A busy node must load only its first page (B9). The traversal API walks up to eight hops breadth-first in pages of 100 paths, but it cannot stop on screen area, cannot cap each node at one page, and does not know where the reader is looking. Expansion has no hop limit (U10), so a server walk bounded by depth would not serve it either.

## Decision

The browser owns the expansion frontier and expands one node at a time with the existing `POST /api/traverse`, `maxDepth: 1`, the current direction and `includeUnavailable: false`.

- An **expansion scheduler** in the web app picks the next nodes to expand: loaded, not yet expanded, positioned inside the expansion area, ordered by hop distance from the current focus over the loaded graph, then by arrival order.
- At most four expansion requests are in flight at once. Each result is merged by stable identity before the next pick.
- A node is **busy** when its first page returns a `NextCursor`. The scheduler keeps that cursor for an on-request **Load more** and never follows it automatically. The busy threshold is therefore the API's page size of 100.
- Expansion stops when no candidate remains inside the expansion area (the area is covered), when no unexpanded node remains at all (everything reachable is loaded), or when the loaded node count reaches the cap. The cap is a soft target: reaching it stops new requests, and requests already in flight complete and merge in full, so the loaded count can exceed the cap by at most the in-flight pages (four pages of up to 100 paths). No result is cut. This applies the user's allowance under U11 to change the cap without pushback; the user chose a soft target over a hard ceiling at architect review, 1 December 2026.
- A viewport change resumes scheduling once the diagram reports that movement has settled (B7).
- Every request carries the exploration's generation. A follow keeps the generation; a direction change, reload or successful contribution save starts a new one, and completions from an older generation are dropped.

The API and store do not change. A batch expansion endpoint is a follow-up if acceptance shows the per-node round trips are too slow ([#289](https://github.com/jamiemitchellconsultants/division-ontology/issues/289)).

## Consequences

Busy-node caps, area-based stopping and nearest-first order all fall out of the browser's own frontier, and the server and its deployment stay as they are. Filling the expansion area takes many small requests; on AWS Lambda this may take several seconds, which Q1 reports. The workspace API sees more traversal calls per reader, each within its existing per-request budget. The depth limit of 8 no longer matters to the explorer. The scheduler must stay the only place that issues expansion requests, so concurrency and generation checks hold.

## Alternatives considered

- **Server multi-hop traversal with `maxDepth` up to 8.** Fewer requests, but it cannot stop on area, cannot cap busy nodes at one page, and bounds expansion by depth. Rejected.
- **A new batch expansion endpoint now.** Far fewer round trips, but a new API operation, server tests and deployment change before any evidence it is needed. Deferred to #289 by the user at the architect phase, 1 December 2026.
- **Unbounded parallel requests.** Faster fill, but it floods the API and the diagram at once, against B4's small steps and Q2. Rejected in favour of a fixed concurrency of four.
