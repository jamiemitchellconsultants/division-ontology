---
feature: 305
slug: rearrange-and-save-graph-layout
phase: po
---

# Rearrange and save graph layout — product vision

[Feature #305](https://github.com/jamiemitchellconsultants/division-ontology/issues/305) · [Product Owner Vision #306](https://github.com/jamiemitchellconsultants/division-ontology/issues/306)

## Problem

The graph explorer places every entity automatically, and that placement does not know which relationships matter. The ones a reader cares about can end up far apart, behind other nodes or lost in a crowd of minor neighbours. Readers have no way to move entities so that the significant ones sit together and draw the eye, and no way to keep an arrangement once they have made it: each visit starts again from the automatic placement. Someone who has worked out how a part of the landscape fits together cannot hand that picture to anyone else. The graph area is also fixed in size, so on a large screen the picture is smaller than it could be.

## Users

The same two groups the graph already serves, in two roles:

- **Business stakeholders** and **technical stakeholders** (architects, analysts, developers) who rearrange the graph to understand it and save arrangements for themselves.
- **Workspace managers** who also arrange views for everyone else: they share arrangements and mark one as the default for an entity.
- Everyone who opens an entity, a named arrangement or a link and sees an arrangement someone else made.

## Outcomes and measures

1. **Readers can bring important relationships forward.** A reader drags entities so that the significant ones are grouped and prominent. *Measure:* in an acceptance walkthrough, a reader regroups the entities of a chosen relationship, and no dragged entity moves while the graph keeps expanding.
2. **Arrangements can be found again.** A saved arrangement can be reopened by its focus entity, by its name, or from a link. *Measure:* each of the three routes restores every saved entity to its saved position, and the first view appears no slower than [#277's time to first view](../incremental-graph-expansion/02-behaviours.md).
3. **Managers can set what others see first.** *Measure:* a reader opening an entity for the first time sees the default arrangement a manager marked for it, and only workspace managers can share an arrangement or mark a default.
4. **Arrangements survive graph changes.** *Measure:* after entities are published or removed, opening an older arrangement keeps the saved positions, places new entities without moving saved ones, drops removed ones, and tells the reader the graph has changed since it was saved.
5. **The graph can fill the window.** *Measure:* a **Maximise** control makes the graph area fill the browser window and keeps filling it when the window is resized; restoring returns the previous page layout with the view unchanged.

## Scope

- Drag entities on the graph to rearrange them. Dragged entities stay where they are put; automatic placement and expansion never move them.
- Save an arrangement with a name. Any reader can save arrangements for themselves only.
- Workspace managers can also save arrangements that everyone can see, and mark one shared arrangement as the default for its focus entity.
- Reopen an arrangement three ways: by opening its focus entity (the marked default, if there is one, otherwise automatic placement as today), by choosing it by name, and from a link.
- When an arrangement is reopened after the graph has changed, keep saved positions, place new entities automatically around them, drop removed ones, and tell the reader.
- A **Maximise** control that makes the graph area fill the browser window, and a way back.

## Out of scope

- Changing how the graph expands, what it loads or the direction choice ([#277](../incremental-graph-expansion/01-vision.md)).
- Styling, colouring, annotating or hiding entities within an arrangement.
- Version history of an arrangement, or comparing two arrangements.
- Links that work without signing in, or that bypass the permissions on the graph.
- Exporting an arrangement as an image or file.
- Browser fullscreen (hiding the browser's own toolbars); **Maximise** fills the browser window only.
- The fixed-height scroll area in the normal page layout ([#304](https://github.com/jamiemitchellconsultants/division-ontology/issues/304)), which stays a separate fix.

## Research

- **Arranging a graph is part of understanding it.** People who arrange graphs by hand make layouts others can use about as well as good automatic ones, and say the act of arranging helped them understand. They mostly put connected or clustered entities near each other and keep groups apart, caring less than algorithms do about crossings. [Dwyer et al. 2009](https://doi.org/10.1109/TVCG.2009.109) · [van Ham & Rogowitz 2008](https://doi.org/10.1109/TVCG.2008.155) · [Purchase, Pilcher & Plimmer 2012](https://doi.org/10.1109/TVCG.2010.269)
- **Position is read as meaning.** Different arrangements of the same network change which entities viewers judge prominent, which they see as bridges and which they see as groups. This supports using placement to direct attention, and warns that a hand-made arrangement tells a story whether or not it is intended. [McGrath, Blythe & Krackhardt 1997](https://doi.org/10.1016/S0378-8733(96)00299-7)
- **Stable positions help people find what they already know.** Preserving the "mental map" when a layout changes keeps readers oriented. Stability makes finding known entities and tracing known paths faster and more accurate, though it makes little difference to general questions about the graph. No controlled study of pinning on its own was found. [Misue et al. 1995](https://doi.org/10.1006/jvlc.1995.1010) · [Archambault, Purchase & Pinaud 2011](https://doi.org/10.1109/TVCG.2010.78) · [Archambault & Purchase 2013](https://doi.org/10.1007/978-3-642-36763-2_42)
- **Other tools save references and positions, and reconcile on reopening.** Neo4j Bloom and Linkurious save named arrangements per user, share them with named users or roles as view-only (with copy-to-edit), and open them from a list or a signed-in link. Both store entity references rather than copies, so removed entities drop out when reopened, but recycled or rebuilt ids break them; stable business keys avoid this. Kumu saves positions per map, lets a map name a default view, and lets new elements float or start fixed. Graph SDKs (ReGraph, KeyLines) keep nodes that have saved coordinates fixed and place only the new ones, and suggest telling the user when saved data is out of date. [Bloom sharing](https://neo4j.com/docs/bloom-user-guide/current/bloom-tutorial/export-data/) · [Bloom deep links](https://neo4j.com/docs/bloom-user-guide/current/bloom-tutorial/deep-links/) · [Linkurious sharing](https://doc.linkurious.com/user-manual/latest/visualization-share/) · [Linkurious data updates](https://doc.linkurious.com/admin-manual/4.0/import-update) · [Kumu architecture](https://github.com/kumu/docs/blob/master/overview/kumus-architecture.md) · [Kumu fixed elements](https://docs.kumu.io/frequently-asked-questions/how-do-keep-elements-from-moving) · [ReGraph save and load](https://developers.cambridge-intelligence.com/examples/regraph/save-and-load)
- **A per-entity default arrangement is unusual.** The nearest prior art is Kumu's per-map default view and Bloom's perspective defaults, which apply only to new scenes. Opening an entity on its marked default and adding new neighbours around it has no direct precedent in the tools reviewed. Same sources as above.
- **The pinned Cytoscape supports what is needed.** Cytoscape 3.35 reports drags (`dragfree`), lets nodes be locked so built-in layouts skip them, and restores saved positions with its preset layout; positions are independent of zoom and pan. Placing new entities around fixed ones is possible with built-in layouts on the unlocked nodes, or better with the fcose or layout-utilities add-ons, which would be new dependencies. A graph area that changes size must tell Cytoscape to resize; browser fullscreen has limited support, notably on iPhone. [Cytoscape events](https://js.cytoscape.org/#events/user-input-device-events) · [Locking](https://js.cytoscape.org/#collection/position--dimensions) · [Preset layout](https://js.cytoscape.org/#layouts/preset) · [cy.resize](https://js.cytoscape.org/#cy.resize) · [fcose](https://github.com/iVis-at-Bilkent/cytoscape.js-fcose) · [layout-utilities](https://github.com/iVis-at-Bilkent/cytoscape.js-layout-utilities) · [Fullscreen API](https://developer.mozilla.org/en-US/docs/Web/API/Fullscreen_API)
