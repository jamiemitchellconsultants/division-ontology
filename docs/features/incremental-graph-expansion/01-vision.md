---
feature: 277
slug: incremental-graph-expansion
phase: po
---

# Incremental graph expansion — product vision

[Feature #277](https://github.com/jamiemitchellconsultants/division-ontology/issues/277) · [Product Owner Vision #278](https://github.com/jamiemitchellconsultants/division-ontology/issues/278)

## Problem

People come to the graph wanting to see everything, then narrow down to the area they care about. Today the explorer works door to door: it shows one entity and its direct neighbours, the reader clicks one neighbour, sees that, clicks the next, and backtracks when the guess was wrong. What they want is to fly over the cityscape: open on an entity they searched for and see it in the wider landscape straight away, with as many hops as are useful on screen, so they can spot what they are looking for by eye and zoom in to it. The view does not need to be complete before anything appears; it can fill in as it loads.

## Users

Everyone who needs to understand the division's landscape. The graph is meant to be the first place both groups go:

- **Business stakeholders** looking for where a business concept sits and what it relates to.
- **Technical stakeholders** (architects, analysts, developers) tracing how concepts and systems connect across repositories.

## Outcomes and measures

1. **A wider view on open.** From a search result, the explorer opens on the chosen entity and shows at least its one-hop neighbours, then keeps adding further hops without the reader doing anything. *Measure:* an acceptance walkthrough shows hops beyond the first appearing with no clicks. Time to first view is measured and reported in testing; there is no target.
2. **Enough graph for the view, not the whole graph.** The loaded graph covers roughly nine times the visible area at the current zoom. Zooming out loads more hops. Interaction stays smooth while it loads; some stutter is acceptable. *Measure:* in testing, the walkthrough reports the loaded extent against the visible area, shows that zooming out adds hops, and confirms the whole graph is not loaded up front.
3. **Fewer false clicks.** A reader looking for an entity several hops from where they started can see it and zoom to it instead of clicking through and backtracking. *Measure:* for the same find-the-entity tasks, the walkthrough counts click-throughs and backtracks with the door-to-door explorer and with this one, and reports the difference.
4. **The graph becomes the initial search space.** A business stakeholder and a technical stakeholder each find a target entity by looking at the graph, then open its details or other documentation from there. *Measure:* both walkthrough tasks reach the target by visual identification and zoom, and only then open details.

## Scope

- Entry is from search: choosing a search result opens the explorer on that entity.
- On open, show the entity with at least its one-hop neighbours, then expand further hops automatically and progressively, drawing what has arrived rather than waiting for everything.
- Keep loading until the loaded graph covers about nine times the visible area at the current zoom, then stop. Load more when the reader zooms out.
- Keep interaction smooth while the graph grows. Readers can pan and zoom to what they spot, and the parts they are already looking at should not jump around as new hops arrive.
- Report time to first view from testing.

This revises one boundary of the [Knowledge Graph Explorer vision](../knowledge-graph-explorer/01-vision.md#out-of-scope), which ruled out a whole-division map. This feature still does not load the whole division, but it does replace the one-hop-at-a-time view with a wider, viewport-driven one.

## Out of scope

- Loading the entire division graph up front.
- Redesigning node and relationship details, notes, or contribution actions; they keep working as they do today.
- New entry points such as deep links or a default landing entity.
- Saving or sharing a view's layout or position.
- Changes to the incoming, outgoing and both direction choice, or to the keyboard neighbour list.

## Research

- **The server already walks more than one hop.** The traversal API accepts a depth of 1 to 8 and walks breadth-first in pages of 100 paths, with a bounded amount of work per request and the walk's position carried in the cursor. The explorer only ever asks for one hop and keeps its loaded records in the browser. ADRs 0019 and 0022 · [Traversal pagination architecture](../traversal-cursor-pagination/03-architecture.md) · [Explorer architecture](../knowledge-graph-explorer/03-architecture.md)
- **The current layout is built for one hop.** The renderer places neighbours in an expanding ring of stable slots around the focus and preserves the viewport as results arrive; a many-hop view will need a different placement. ADR 0023 · [Explorer architecture](../knowledge-graph-explorer/03-architecture.md)
- **Cytoscape can grow a graph without reshuffling it.** Its performance guide sets no node limit but names the costly features (labels, curved and parallel edges, arrows, transparency) and recommends batching updates and hiding labels when zoomed out. Add-on layouts can place new nodes beside an already-placed neighbour and refine without moving pinned nodes. An experimental WebGL renderer (since 3.31) helps only at thousands of nodes. The visible area is available as an extent, which is one way to express the nine-times rule. [Performance guide](https://github.com/cytoscape/cytoscape.js/blob/unstable/documentation/md/performance.md) · [cy.extent](https://js.cytoscape.org/#cy.extent) · [WebGL preview](https://blog.js.cytoscape.org/2025/01/13/webgl-preview/) · [layout-utilities](https://github.com/iVis-at-Bilkent/cytoscape.js-layout-utilities) · [fcose](https://github.com/iVis-at-Bilkent/cytoscape.js-fcose)
- **Comparable tools expand by hand; viewport-driven loading is a research idea.** Neo4j Bloom, Linkurious and Kumu all start from a search or seed and expand manually, with node limits, supernode thresholds or degree steps. Level of detail (fading labels, clustering) is common in KeyLines, yFiles and Ogma. Viewport- and zoom-driven loading appears in research such as GraphMaps, whose authors warn that a sudden burst of new nodes disrupts the reader's mental map; they and others rank what is shown by importance as well as distance. [Neo4j Bloom](https://neo4j.com/docs/bloom-user-guide/current/bloom-visual-tour/settings-drawer/) · [Linkurious expand](https://doc.linkurious.com/user-manual/3.1/expand) · [Kumu focus](https://docs.kumu.io/guides/focus) · [KeyLines detail on zoom](https://keylines.cambridge-intelligence.com/detailonzoom.htm) · [GraphMaps](https://arxiv.org/pdf/1705.05479)
- **Overview first, from a search hit.** Shneiderman's "overview first, zoom and filter, then details-on-demand" supports opening wide, and van Ham and Perer's "search, show context, expand on demand" supports starting from a search hit with its context. Studies of layout stability are mixed overall but find it helps readers find and revisit places, which is what zooming to a spotted entity depends on. [Shneiderman 1996](https://drum.lib.umd.edu/items/155a868e-fb83-4115-9899-9187ea8c0498) · [van Ham & Perer 2009](https://dig.cmu.edu/publications/2009-doigraphs.html) · [Misue et al. 1995](https://typeset.io/papers/layout-adjustment-and-the-mental-map-36y8o59qtx) · [Archambault & Purchase 2013](https://research.monash.edu/en/publications/the-map-in-the-mental-map-experimental-results-in-dynamic-graph-d/)
- **How to measure false clicks and smoothness.** Smith's lostness measure compares nodes visited, distinct nodes visited and the shortest path, which fits counting click-throughs and backtracks. Nielsen's response-time limits (0.1 s, 1 s, 10 s) and Liu and Heer's finding that an extra 500 ms of latency reduces exploration give a frame for "smooth, with some stutter". [Lostness](https://www.frontiersin.org/journals/psychology/articles/10.3389/fpsyg.2020.578154/full) · [Nielsen response times](https://www.nngroup.com/articles/response-times-3-important-limits/) · [Liu & Heer 2014](https://idl.uw.edu/papers/latency)
- **Test tooling needs timing.** The graph regression suite drives navigation, paging and contributions in Playwright but does not measure timing, so reporting time to first view needs new instrumentation. [graph-regression](../../../deploy/workspace/graph-regression/)
