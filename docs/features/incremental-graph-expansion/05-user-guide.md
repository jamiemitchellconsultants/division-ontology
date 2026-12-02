---
feature: 277
slug: incremental-graph-expansion
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Explore the knowledge graph

Use the graph to see where a business concept fits or to trace how components connect across repositories. Search for a starting point and use each node's label and source to identify the right result.

## Open a graph and let it fill (B1–B4)

Choose a search result or use **Open graph** from an entity page. The explorer shows the entity in focus and its direct neighbours first. While **Filling in the graph…** is visible, more nodes and connections appear around what is already drawn. Use **Incoming**, **Outgoing**, or **Both** to choose which relationships to follow.

## Reveal more by moving the view (B6–B8, B18)

Zoom out to reveal more nearby nodes. Drag the canvas to pan, then pause to let the explorer fill the new area. Previously loaded nodes keep their positions as you zoom in or return to an earlier area. The status tells you when the visible area is loaded, everything reachable is loaded, or the graph has reached its limit.

## Open a busy node's next page (B9)

Choose the **+** badge at the top right of a busy node to load its next page. You can also select the node and choose **Load more connections for …** in its details. The explorer keeps the current view and focus.

## Keep exploring after the cap (B10)

When the graph reaches its size limit, you can still inspect and follow loaded nodes or use **Load more** on one busy node. Change direction or reload to start a fresh view.

## Read labels and inspect details (B11, B14, B16)

Zoom in to read labels that disappear at a wide zoom. Choose a node or relationship to open its details while keeping your place. Look for the target by label and source, then open its details or a documentation link when available.

## Follow a node and go back (B19)

Use **Follow** to centre the view on a node and expand around it. Use **Back** to return to the previous focus, view and selection. If you changed direction, reloaded, or saved a contribution since leaving the previous focus, **Back** reopens that focus in its previous direction and reports that the view was reloaded.

## Use the keyboard neighbour list (B17)

Tab to **Neighbour list** and open it. Its rows describe the focus's direct connections. Tab to a row's inspect or **Follow** action and press Enter. Use **Back** to return to the earlier view.

## Recover your current view (B12)

Choose **Retry** when loading fails. The nodes already on the screen stay in place while expansion resumes. If the workspace reports that results have changed, choose **Reload** to start again from the current focus with fresh data.

The [acceptance walkthrough](05-acceptance.md) records the comparison with the earlier explorer (B15).
