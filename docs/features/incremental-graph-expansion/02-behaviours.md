---
feature: 277
slug: incremental-graph-expansion
phase: analyst
sources: [01-vision.md]
---

# Incremental graph expansion — behaviours

[Feature #277](https://github.com/jamiemitchellconsultants/division-ontology/issues/277) · [Analyst Behaviours #279](https://github.com/jamiemitchellconsultants/division-ontology/issues/279)

The scenarios follow the four outcomes in the [vision](01-vision.md) and the product owner's handoff on #277. They change how the [Knowledge Graph Explorer](../knowledge-graph-explorer/02-behaviours.md) fills its view. Where a behaviour here replaces one of that feature's, it names it as `knowledge-graph-explorer#B<n>`. Every other explorer behaviour, including details, contributions, direction choice and the neighbour list, carries on unchanged.

The **view area** is the part of the graph visible on screen at the current zoom and position. The **expansion area** is the view area grown by one view width on the left and right and one view height above and below: three views by three, nine times the view area, centred on the view.

## Behaviours

### Outcome 1 — A wider view on open

#### B1 — Open on the searched entity and show it straight away (P1)

**Given** a reader has searched for an entity, **when** they choose a search result, **then** the explorer opens with that entity in focus and draws it with its direct neighbours as soon as they arrive, without waiting for any further hops. The same applies to every existing route into the explorer. Replaces how `knowledge-graph-explorer#B1` fills the view; its identity and source rules are unchanged.

#### B2 — Keep expanding without being asked (P1)

**Given** the explorer shows the focus and its direct neighbours, **when** the reader does nothing, **then** the explorer goes on to load the next hop and the one after, nearest hops first, and draws each new node and relationship as it arrives. There is no limit on the number of hops; expansion stops only for the reasons in B18. The current direction choice applies at every hop: **Incoming** follows only incoming relationships, **Outgoing** only outgoing ones, **Both** follows both.

#### B3 — Show that expansion is in progress (P1)

**Given** automatic expansion is loading, **when** the reader looks at the explorer, **then** a status says the graph is still filling in. When expansion stops, the status says why: the expansion area is covered, everything reachable is loaded, the loaded-graph cap is reached (B10), or loading failed (B12). The status is text, so it is available to assistive technology.

#### B4 — Keep what the reader is looking at in place (P1)

**Given** some nodes are already drawn, **when** further hops arrive, **then** the nodes already drawn do not move, new nodes are placed near the node they connect to, and the viewport does not change. New hops join the view in small steps rather than all at once.

### Outcome 2 — Enough graph for the view, not the whole graph

#### B18 — Stop when the expansion area is covered (P1)

**Given** automatic expansion is running, **when** every loaded node inside the expansion area has been expanded, is busy (B9) or has failed (B12), **then** the expansion area is covered and expansion stops. It also stops when every node reachable from the focus in the current direction is loaded, or when the loaded-graph cap is reached (B10). Parts of the expansion area may stay empty, because new nodes are placed outward from the node they connect to; zooming out or panning continues expansion (B6, B7). The whole graph is never requested up front.

#### B6 — Load more when the reader zooms out (P1)

**Given** expansion has stopped because the expansion area is covered, **when** the reader zooms out, **then** the expansion area grows with the new view area and expansion resumes until it is covered again (B18).

#### B7 — Load more when the reader pans (P1)

**Given** expansion has stopped because the expansion area is covered, **when** the reader pans and then stops moving, **then** the expansion area moves with the view and expansion resumes for the loaded nodes that have come into it, until it is covered again (B18). Loading starts once the reader stops moving, not on every movement.

#### B8 — Keep loaded graph when zooming in or panning back (P1)

**Given** the reader zooms in or pans back over an area they have seen, **when** the view changes, **then** everything already loaded stays loaded and in place, and nothing is fetched again. Following a node keeps it too (B19). Loaded graph is released only when the reader changes direction, reloads, or leaves the explorer.

#### B9 — Hold back a busy node's long tail (P1)

**Given** a node has more relationships in the current direction than the busy-node threshold, **when** automatic expansion reaches it, **then** the explorer loads only its first page of relationships, marks the node with the number still to load ("+N more" or "more to load" when the total is not known), and continues expanding elsewhere. Choosing the marker loads that node's next page through the existing **Load more**, as in `knowledge-graph-explorer#B8`, without moving the focus or viewport. Automatic expansion never continues past the first page of a busy node on its own.

#### B10 — Stop at the loaded-graph cap and say so (P1)

**Given** automatic expansion is running, **when** the loaded graph reaches the loaded-graph cap (Q10), **then** expansion stops requesting more, the status says the cap is reached, and zooming out or panning no longer loads more. The reader can still inspect, follow, use **Load more** on a single node, change direction or reload.

#### B11 — Hide labels that are too small to read (P2)

**Given** the reader has zoomed out so far that labels would be too small to read, **when** the graph is drawn, **then** labels are hidden and reappear as the reader zooms back in. Nodes remain selectable, and the focus's connections remain available as text in the neighbour list.

#### B12 — Keep what has loaded when expansion fails (P1)

**Given** automatic expansion is running, **when** a request fails with a temporary error, **then** what has loaded stays in place, expansion pauses, and the status offers a retry that resumes from where it stopped. **Given** the published snapshot or workspace contributions have changed under the expansion, **when** the explorer detects it, **then** it says the results have changed and offers **Reload**, which restarts from the focus as in B1; the loaded graph is marked out of date until then, as in `knowledge-graph-explorer#B10`.

### Outcome 3 — Fewer false clicks

#### B19 — Follow a node by flying to it (P1)

**Given** a wide view is loaded, **when** the reader follows a node, **then** that node becomes the focus, the view moves to centre on it, everything already loaded stays, and expansion continues around the new view area as in B6, B7 and B18. **Given** the reader has not changed direction, reloaded or saved a contribution since leaving an earlier focus, **when** they use **Back**, **then** the previous focus, viewport and selection return and nothing is fetched. **Given** they have done one of those since, **when** they use **Back**, **then** the previous focus and direction return, expansion restarts from that focus as in B1, the view is fitted to the focus, and the explorer says the view was reloaded. Replaces the focus change in `knowledge-graph-explorer#B2` and the restore in `knowledge-graph-explorer#B3`; changing direction still starts afresh from the current focus.

#### B14 — Select without moving (P1)

**Given** a wide view is loaded, **when** the reader selects a node or relationship anywhere in it, **then** its details open as in `knowledge-graph-explorer#B6` and the focus, viewport and loaded graph stay as they were.

#### B15 — Report false clicks against the door-to-door explorer (P1)

**Given** the find-the-entity task set (Q5), **when** acceptance runs each task once with the door-to-door explorer and once with this one, **then** it counts, for each run, follows plus Back presses beyond the shortest path to the target, and reports both counts and their difference per task. The run passes when every task reaches its target; the counts are reported, not judged.

### Outcome 4 — The graph becomes the initial search space

#### B16 — Find by eye, then open details (P1)

**Given** a business reader and a technical reader each start from a search result with a target entity two or three hops away, **when** they look at the wide view, **then** each can identify the target from its label and source, zoom to it, and open its details or follow its links to other documentation without first following any intermediate node.

#### B17 — Keep the keyboard route (P1)

**Given** a wide view is loaded, **when** a keyboard user opens the neighbour list, **then** it lists the focus's direct connections, as in `knowledge-graph-explorer#B4`, and following one flies to it as in B19. The list is not extended to every loaded node.

## Quality attributes

| Id | Statement and measure | Serves |
| --- | --- | --- |
| Q1 | **Time to first view** is measured and reported for every acceptance run: from choosing a search result to the focus and its first page of direct neighbours being drawn, and to expansion stopping. No target is set. | Outcome 1 |
| Q2 | **Responsiveness while expanding.** On the reference large fixture (U16), with expansion running up to the cap, no single pan or zoom gesture is unresponsive for more than 500 ms, measured as the longest gap between input and the next drawn frame. Shorter stutters are acceptable and reported. The 500 ms limit may be changed by any later phase without pushback (U12). | Outcomes 1, 2 |
| Q9 | **Coverage.** On the reference large fixture, when expansion stops because the expansion area is covered, no loaded node inside the expansion area is unexpanded: each is expanded, busy or failed. Acceptance also reports, without judging it, the share of the three-by-three grid of view-sized cells that contain loaded nodes. | Outcome 2 |
| Q10 | **Loaded-graph cap.** Once the loaded nodes in an open view reach the cap (default 1,500, configurable), expansion requests no more pages; pages already requested complete and are kept in full, so the count may exceed the cap by at most the pages in flight. Acceptance shows expansion stopping at the cap on the reference large fixture and reports the final count and browser memory. The 1,500 value may be changed by any later phase without pushback (U11). | Outcome 2 |
| Q5 | **False-click task set.** At least four find-the-entity tasks on the Order Fulfilment fixture, with targets two and three hops from the start, at least one each for a business reader and a technical reader. The set is fixed before either explorer is measured and used unchanged for both. | Outcome 3 |
| Q6 | **Layout stability.** While further hops arrive, no node already drawn moves; acceptance compares the positions of the first page of nodes before and after expansion stops. | Outcomes 1, 3 |
| Q7 | **Accessibility.** The expansion status (B3) and the cap and failure messages (B10, B12) are announced to assistive technology, and every action in this feature is available from the keyboard, meeting WCAG 2.2 AA as the explorer does today. | All |
| Q8 | **Access and data.** The explorer reads only what the reader's existing `ReadKnowledgeGraph` permission allows, excludes unavailable endpoints as today, and stores no loaded graph beyond the open explorer. | All |

## Uncertainties

| Id | Question | Decision or deferral |
| --- | --- | --- |
| U1 | Does panning load more, or only zooming out? | **User:** panning loads too. The expansion area follows the view; loading starts once the reader stops moving (B7). |
| U2 | Does zooming in or panning away unload anything? | **User:** nothing is unloaded within a view; a cap stops growth (B8, B10, Q10). |
| U3 | How is a very busy node treated? | **User:** first page only, with a "+N more" marker and **Load more** on request (B9). The threshold starts at the traversal page size of 100; tuning it is for the architect. |
| U4 | What does following a node do in a wide view? | **User:** fly to it, keep what is loaded, keep expanding; **Back** restores the previous focus and viewport (B19; see U18 for Back after a reload). |
| U5 | How does acceptance count false clicks? | **User:** follows plus Back presses beyond the shortest path, reported against the door-to-door baseline, with no target (B15, Q5). |
| U6 | What exactly is "nine times the visible area"? | **Analyst's call:** the three-by-three block of view-sized areas centred on the view (the expansion area), measured in the graph's drawn positions. The area is **covered** when every loaded node inside it is expanded, busy or failed (B18, Q9). Amended after architect pushback, 1 December 2026: "the loaded graph covers the whole area" could not be tested, because unloaded graph has no position, and outward placement leaves empty patches that only zooming out or panning fills. The user accepted this definition at architect review. |
| U7 | In what order does the view fill? | **Analyst's call:** nearest hops first (B2). Ranking by importance, which comparable tools and research use, is deferred as out of scope; the architect may raise it if hop order fails Q9. |
| U8 | What if the reachable graph is smaller than the expansion area? | **Analyst's call:** expansion stops and the status says everything reachable is loaded (B3, B18). Disconnected parts of the graph are not shown, as today. |
| U9 | Does the direction choice apply beyond the first hop? | **Analyst's call:** yes, at every hop (B2). Changing it starts afresh, as today. |
| U10 | Is expansion limited by hop count? | **Analyst's call:** no, only by area, reachability and the cap (B2, B18). Any depth limit in the traversal API is the architect's to work around. |
| U11 | What is the cap? | **Analyst's call:** 1,500 nodes, configurable (Q10), based on the Cytoscape research in the vision. **User:** any later phase may change the number without raising pushback, recording the new value and its reason in that phase's artefact. **User**, at architect review, 1 December 2026: the cap is a soft target; in-flight pages complete in full (Q10). |
| U12 | How smooth is smooth enough? | **Analyst's call:** no gesture unresponsive for more than 500 ms (Q2), following the latency research in the vision; shorter stutter is acceptable. **User:** any later phase may change the limit without raising pushback, recording the new value and its reason in that phase's artefact. |
| U13 | Should labels hide when zoomed out? | **Analyst's call:** yes, as P2 (B11), with the neighbour list as the text route. |
| U14 | Do other existing entry routes, such as the entity page, also open the wide view? | **Analyst's call:** yes (B1). No new entry points are added. |
| U15 | How do contribution saves interact with a wide view? | **Analyst's call:** as today, a successful save refreshes from the focus (`knowledge-graph-explorer#B13`), which now restarts expansion as in B1. |
| U16 | Which fixture exercises the cap and the expansion area? | **Deferred to implementation and acceptance:** a reference large fixture big enough to reach the cap is needed; the Order Fulfilment fixture is too small. Its construction is for the developer and user. |
| U17 | Should the neighbour list cover every loaded node? | **Out of scope** per the vision; it stays the focus's direct connections (B17). |
| U18 | What does **Back** restore after a direction change, reload or save has released the loaded graph? | **Analyst's call** (architect pushback, 1 December 2026): the focus and direction, with expansion restarted and the view fitted to the focus, and the reader told the view was reloaded. A saved viewport cannot match a fresh placement (B19). |

## Terms

This feature introduces no new shared ontology terms. It uses the existing TraversalCursor and TraversalPage for continuation and the explorer's interface terms **focus**, **neighbour list** and **viewport**. It adds interface terms that describe the screen, not the domain: **view area**, **expansion area**, **busy node** and **loaded-graph cap**, defined above and in B9, B18 and Q10.

## Retired behaviours

Retired in the amendment answering the architect's pushback of 1 December 2026.

| Id | Was | Reason | Replaced by |
| --- | --- | --- | --- |
| B5 | Stop when the loaded graph covers the whole expansion area | Could not be built or tested: unloaded graph has no position, and outward placement leaves empty patches inside the area. The stop condition's meaning changed. | B18 |
| B13 | Follow by flying; **Back** returns the previous focus and viewport | **Back** cannot restore a viewport after a direction change, reload or save has released the loaded graph. The meaning narrowed. | B19 |
| Q3 | At most 1,500 loaded nodes per open view | The user chose a soft cap: in-flight pages complete in full, so the count can exceed the cap. | Q10 |
| Q4 | Every part of the expansion area that contains reachable graph has loaded nodes | Not testable: unloaded graph has no position. | Q9 |
