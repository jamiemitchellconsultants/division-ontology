---
feature: 277
slug: incremental-graph-expansion
phase: architect
sources: [01-vision.md, 02-behaviours.md]
---

# Incremental graph expansion — architecture

[Feature #277](https://github.com/jamiemitchellconsultants/division-ontology/issues/277) · [Architect Structure #280](https://github.com/jamiemitchellconsultants/division-ontology/issues/280)

This design serves the [behaviours](02-behaviours.md) and [vision](01-vision.md). It changes the existing [Knowledge Graph Explorer](../knowledge-graph-explorer/03-architecture.md) in the browser only; the workspace API, store and deployment stay as they are. The decisions are ADRs 0045–0048. ADR 0046 supersedes ADR 0022 and ADR 0047 supersedes ADR 0023; those two files are left unedited until a process for superseding another feature's ADR exists ([#290](https://github.com/jamiemitchellconsultants/division-ontology/issues/290)).

## Components

| Component | Responsibility | Behaviours and qualities |
| --- | --- | --- |
| **Explorer page and navigation** (`GraphExplorer.razor`) | Entry from search and the existing routes. Owns focus, selection, direction and the Back stack of focus, direction, viewport and selection entries. Follow flies to a node; Back restores within the exploration or starts a new one. Starts a new exploration on direction change, reload or successful save. | B1, B19, B14, B16 |
| **Exploration store** (replaces `GraphNeighbourhood`) | One loaded graph per exploration, keyed by stable identity, with each node's expansion state and kept busy-node cursor, the exploration's direction, generation and snapshot id, and the loaded-node count against the cap. Computes hop distance from the current focus over the loaded graph. | B2, B18, B8, B9, B10, B12, Q10, Q8 |
| **Expansion scheduler** (new, web services) | Picks candidates inside the expansion area, nearest hop first; issues one-hop traversal requests through `WorkspaceClient`, at most four at once; merges results; marks busy nodes; decides the stop reason; pauses on temporary failure; drops stale-generation completions; detects snapshot change. | B2, B3, B18, B6, B7, B9, B10, B12 |
| **Diagram module** (`graph-diagram.mjs`, Cytoscape) | Neighbour-anchored placement that never moves placed nodes; batched arrival per frame; label hiding; busy marker; reports expansion-area candidates after each batch and when the viewport settles; flies the view to a followed node; records metrics. | B4, B6, B7, B9, B11, B19, Q2, Q9, Q6 |
| **Status, neighbour list and toolbar** (native HTML) | Text status for expanding, stopped (area full, all reachable, cap) and failed, announced politely to assistive technology, with retry and reload actions. Neighbour list of the focus's direct connections, unchanged except that follow flies. | B3, B10, B12, B17, Q7 |
| **Inspector and contribution forms** (unchanged) | Details on selection without moving the view; existing contribution flows. A successful save asks the explorer for a new exploration. | B14, B16 |
| **Workspace API, store and journal** (unchanged) | `POST /api/traverse` with `maxDepth: 1`, existing read permission and unavailable-endpoint rules, cursor and snapshot validation. | B2, B9, B12, Q8 |
| **Expansion acceptance harness** (graph regression suite) | Reference large fixture generator, metrics collection, coverage sampling, layout-stability comparison, and the false-click task runner against a recorded door-to-door baseline. | B15, Q1, Q2, Q10, Q9, Q5, Q6 |

## Structure

```mermaid
flowchart LR
    Search[Search and entity routes] --> Page[Explorer page and navigation]
    Page <--> Store[Exploration store]
    Page --> Sched[Expansion scheduler]
    Sched <--> Store
    Sched --> Client[WorkspaceClient]
    Client <-->|POST /api/traverse, maxDepth 1| API[Workspace API]
    Store --> Diagram[Diagram module]
    Store --> List[Status, neighbour list and toolbar]
    Diagram -->|area candidates, viewport settled| Sched
    Diagram -->|select, follow, load more| Page
    List -->|follow, retry, reload| Page
    Page <--> Inspect[Inspector and contribution forms]
    Diagram -.->|window.__graphMetrics| Harness[Expansion acceptance harness]
```

### Expansion loop

The viewport counts as settled when no viewport event has arrived for a short delay. 250 ms is advisory, not a requirement: the developer may tune it.


1. Entry, a direction change, **Reload** or a successful save creates a new exploration at the focus with a new generation, and requests the focus's first one-hop page. The diagram draws the focus and its neighbours as soon as that page arrives (B1). [ADR 0045](../../adr/0045-drive-wide-expansion-from-the-browser-with-one-hop-traversal.md)
2. After each placement batch, the diagram reports the ids of unexpanded nodes inside the expansion area: `cy.extent()` grown by one view width left and right and one view height above and below. [ADR 0047](../../adr/0047-place-new-nodes-beside-placed-neighbours-without-moving-them.md)
3. The scheduler orders those candidates by hop distance from the current focus, then arrival order, and keeps up to four one-hop requests in flight, using the exploration's direction. Each response is merged by stable identity. A first page that returns a `NextCursor` marks the node busy and keeps the cursor for **Load more** (B9).
4. Expansion stops issuing requests when the loaded-node count reaches the cap (B10); the cap is a soft target, so requests already in flight complete and merge in full, and the count may exceed the cap by at most the in-flight pages. Expansion also stops when no unexpanded node remains (everything reachable is loaded), or when no unexpanded node lies inside the expansion area (the area is covered) (B18). The stop reason goes to the status (B3).
5. When the reader zooms or pans and the viewport has settled, the diagram reports new candidates and the scheduler resumes (B6, B7). Zooming in or panning back reports no new candidates and fetches nothing (B8).
6. A temporary failure pauses the scheduler, keeps the failed node retryable and offers **Retry** (B12). A response with a different snapshot id, or `staleCursor` on **Load more**, marks the exploration out of date and offers **Reload**. One-hop requests carry no cursor, so a contribution made by someone else while the view fills is not detected: the loaded graph can mix records from before and after it until the next **Reload**, direction change, the explorer's own save, or a `staleCursor` on **Load more**. This is accepted for this feature (user, architect review, 1 December 2026).

### Navigation

Following a node pushes the current Back entry, sets the new focus, animates the view to centre on it, and lets the scheduler continue around the new view; hop distances are recomputed from the new focus (B19). Selecting opens the inspector and changes nothing else (B14). Back within the same exploration restores focus, viewport and selection with no fetch; Back to an entry from an earlier exploration starts a new exploration at that entry's focus and direction and says the view was reloaded. [ADR 0046](../../adr/0046-hold-one-loaded-graph-per-exploration.md)

### Placement and drawing

New nodes are placed beside their first placed neighbour, in the free slot on a ring around it nearest the outward direction, checked against an occupancy grid; no placed node is ever moved (B4, Q6). Arrivals are added in one batch per animation frame, a bounded number at a time. Labels hide below a minimum on-screen size (B11). Straight edges are used except where parallel edges need separate curves. A busy node shows a "more to load" badge that dispatches **Load more**; traversal responses carry no relationship totals, so no count is shown, as B9 allows. The batch expansion endpoint in [#289](https://github.com/jamiemitchellconsultants/division-ontology/issues/289) is where a relationship total would be added so the badge can show "+N more".

## Deployment and runtime

- **No server or infrastructure change.** The feature ships in the existing `RuntimeKnowledge.Web` static assets through the same Docker web image, AWS packaging script, Caddy on Mac and home lab, and S3 and CloudFront on AWS. The pinned Cytoscape module is unchanged and no new browser dependency is added.
- **Configuration.** The loaded-node cap (default 1,500) and the expansion concurrency (default 4) are read from the existing public web configuration, so the cap can be changed without a build (Q10, U11).
- **Load on the API.** Each open explorer may issue several hundred one-hop traversal calls while filling, at most four at a time per reader, each within the existing per-request budget. If acceptance shows this is too slow or too heavy, the batch endpoint in [#289](https://github.com/jamiemitchellconsultants/division-ontology/issues/289) is the follow-up.
- **Acceptance environments** load the reference large fixture in addition to the Order Fulfilment fixture; production snapshots never include it. The metrics object ships in every build and holds only timings, counts, ids and positions. [ADR 0048](../../adr/0048-measure-graph-expansion-in-the-browser-acceptance-harness.md)

## Traceability

| Id | Components and mechanism |
| --- | --- |
| B1 | Explorer page creates an exploration at the searched entity; scheduler's first request; diagram draws on arrival. |
| B2 | Scheduler expands candidates by hop distance with the exploration's direction; no depth limit because each request is one hop. |
| B3 | Scheduler's stop reason and progress drive the HTML status region. |
| B4 | Diagram's neighbour-anchored placement never moves placed nodes; per-frame batches. |
| B18 | Scheduler stops when no candidate lies inside the expansion area, nothing is unexpanded, or the cap is reached. |
| B6 | Diagram reports new candidates after zoom-out settles; scheduler resumes. |
| B7 | Diagram's viewport-settled report after panning; scheduler resumes. |
| B8 | Exploration store keeps all loaded records within an exploration; released only by a new exploration or leaving. |
| B9 | Scheduler marks a node busy when its first page has a `NextCursor`; store keeps the cursor; diagram badge dispatches **Load more**. |
| B10 | Store counts loaded nodes against the configured cap; scheduler stops; status says so. |
| B11 | Diagram uses `min-zoomed-font-size`; neighbour list remains the text route. |
| B12 | Scheduler pauses on temporary failure with retry; snapshot-id mismatch or `staleCursor` marks the exploration out of date and offers **Reload**. |
| B19 | Explorer page's follow pushes a Back entry and flies the view; store keeps the exploration; scheduler continues. Back within the exploration restores focus, viewport and selection without fetching; Back to an entry from an earlier exploration starts a new one, fits the view and says it was reloaded. |
| B14 | Inspector opens on selection; page, store and diagram are untouched. |
| B15 | Acceptance harness's false-click task runner and recorded door-to-door baseline. |
| B16 | Wide view from the scheduler and placement; inspector opens details and evidence links. |
| B17 | Neighbour list lists the focus's direct connections; follow uses the same fly action. |
| Q1 | Diagram's first-view and expansion-stopped marks, reported by the harness. |
| Q2 | Diagram's input-to-frame gap measurement; per-frame batching, straight edges and label hiding keep gaps short. |
| Q10 | Configurable soft cap in the exploration store: no new requests once reached, in-flight pages merge in full; harness reports the final count and memory at the cap on the large fixture. |
| Q9 | Harness checks at expansion stop that no loaded node inside the expansion area is unexpanded, and reports the share of the three-by-three grid of view-sized cells that contain loaded nodes. |
| Q5 | Harness's fixed task set on the Order Fulfilment fixture. |
| Q6 | Harness compares recorded first-page positions before and after expansion stops; placement never moves nodes. |
| Q7 | HTML status announced politely; all actions available from the keyboard as today. |
| Q8 | Existing API permissions and unavailable-endpoint rules; exploration store is in memory for the open explorer only. |

## Decisions

- [ADR 0045 — Drive wide expansion from the browser with one-hop traversal](../../adr/0045-drive-wide-expansion-from-the-browser-with-one-hop-traversal.md)
- [ADR 0046 — Hold one loaded graph per exploration](../../adr/0046-hold-one-loaded-graph-per-exploration.md) (supersedes ADR 0022)
- [ADR 0047 — Place new nodes beside placed neighbours without moving them](../../adr/0047-place-new-nodes-beside-placed-neighbours-without-moving-them.md) (supersedes ADR 0023)
- [ADR 0048 — Measure graph expansion in the browser acceptance harness](../../adr/0048-measure-graph-expansion-in-the-browser-acceptance-harness.md)
