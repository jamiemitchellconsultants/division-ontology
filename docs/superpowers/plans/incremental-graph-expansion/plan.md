---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Incremental Graph Expansion Implementation Plan

> **For agentic workers:** Use `superpowers:subagent-driven-development` or `superpowers:executing-plans` to build this plan task by task after the plan PR is merged. Steps use checkbox syntax for tracking. Read the matching task in the detailed plan before writing its tests. Build one increment per session and stop at each increment boundary.

**Goal** Replace the explorer's one-hop, door-to-door view with a wide view that opens on the searched entity and expands automatically, nearest hops first, to cover the expansion area, resuming on zoom-out and pan.

**Architecture** The browser owns the expansion frontier. An exploration store holds one loaded graph per exploration. An expansion scheduler expands the loaded nodes inside the expansion area with the existing one-hop `POST /api/traverse`, at most four requests at a time. `graph-diagram.mjs` places new nodes beside a placed neighbour, never moves a placed node, and tells the scheduler which nodes are inside the area. There is no server change.

**Tech stack** .NET 10.0.402 with the `runtime/global.json` patch policy, Blazor WebAssembly, Cytoscape.js 3.35.0 (pinned, unchanged), xUnit and bUnit, Node.js `node:test`, and the existing Playwright graph regression suite.

**Spec** [Vision](../../../features/incremental-graph-expansion/01-vision.md) · [Behaviours B1–B19, Q1–Q10](../../../features/incremental-graph-expansion/02-behaviours.md) · [Architecture and ADRs 0045–0048](../../../features/incremental-graph-expansion/03-architecture.md). The increment names below link to the detailed plans.

## Increments

The workspace's authentication, CI and deployment already serve the explorer, so no walking-skeleton increment is needed. Increment 1 replaces the explorer's state model and is itself the thinnest end-to-end slice: it is deployable on its own.

| Increment | Behaviour ids | Quality attributes to respect | Tasks |
| --- | --- | --- | --- |
| [1 — Expand on open](../../../detailed-implementations/incremental-graph-expansion/i1-expand-on-open.md) | B1, B2, B3, B4, B9, B10, B12, B18 | Q2, Q6, Q7, Q8, Q10 | 1–5 |
| [2 — Follow the view](../../../detailed-implementations/incremental-graph-expansion/i2-follow-the-view.md) | B6, B7, B8 | Q2, Q9 | 6–7 |
| [3 — Fly to a node](../../../detailed-implementations/incremental-graph-expansion/i3-fly-to-a-node.md) | B14, B17, B19 | Q6, Q7 | 8–9 |
| [4 — Measure for acceptance](../../../detailed-implementations/incremental-graph-expansion/i4-measure-for-acceptance.md) | B15, B16 | Q1, Q2, Q5, Q6, Q9, Q10 | 10–13 |
| [5 — Level of detail](../../../detailed-implementations/incremental-graph-expansion/i5-level-of-detail.md) | B11 | Q2, Q7 | 14 |
| [A1 — Incremental diagram updates (amendment for #282)](../../../detailed-implementations/incremental-graph-expansion/a1-incremental-diagram-updates.md) | none new; keeps B2, B4, B6, B7, B9, B14, B19 | Q2, Q6, Q10 | 15–16 |

- All behaviours are P1 except B11 (P2), which is last.
- B12 (failure and out-of-date handling) is in increment 1 rather than with navigation, because automatic expansion issues many requests and is not deployable without retry and reload.
- In increment 1, **Follow** starts a new exploration at the followed node and **Back** reloads the previous one. This keeps the explorer usable between increments 1 and 3, and B19 replaces it in increment 3.
- B16 depends on every earlier increment, so it is proven in increment 4, where the acceptance tasks exist.

## Global constraints

- Work on `feature/incremental-graph-expansion/dev-build` once this plan's PR has merged and the build gate opens. Each task starts with its focused failing tests and ends with its own commit and push.
- Expansion requests use `POST /api/traverse` with `maxDepth: 1`, `includeUnavailable: false` and the exploration's direction (`both`, `incoming` or `outgoing`). Never request more than one hop.
- At most **4** expansion requests in flight (configurable). Loaded-node cap **1,500** (configurable) is a **soft** cap: reaching it stops new requests; in-flight pages merge in full (Q10, U11).
- A node is **busy** when its first one-hop page returns a `NextCursor`. Never follow a busy node's cursor automatically.
- The **expansion area** is `cy.extent()` grown by one view width left and right and one view height above and below. It is **covered** when every loaded node inside it is expanded, busy or failed (B18).
- The viewport counts as settled after a short pause in viewport events; **250 ms** is advisory and may be tuned.
- No pan or zoom gesture may be unresponsive for more than **500 ms** on the reference large fixture (Q2). This limit may be changed by any later phase without pushback (U12).
- Placed nodes never move after placement (B4, Q6). Add no layout extension or other browser dependency.
- Loaded graph lives only in the open explorer's memory (Q8). The route still encodes only the entry entity.
- No change to the workspace API, store, contracts, OpenAPI document or infrastructure. Leave ADRs 0022 and 0023 unedited.
- Configuration lives in `runtime/RuntimeKnowledge.Web/wwwroot/appsettings.json` under `GraphExpansion` (`LoadedNodeCap`, `Concurrency`), next to `Identity` and `EvidenceRepositories`.

## Review focus

1. **Direction change or reload while requests are in flight.** Completions from the old generation must be dropped, so the new view never mixes directions (Task 2).
2. **Snapshot changes mid-expansion.** A page with a different `SnapshotId` marks the exploration out of date, stops new requests and offers **Reload**. It must not merge (Tasks 1 and 2).
3. **A node reached from two parents, a self-loop, or two parallel edges with the same label.** Each node is placed once and requested once, and both edges stay distinct (Tasks 1 and 3).
4. **The diagram module fails to load.** With no geometry there are no area candidates. The explorer shows the focus's first page in the neighbour list, the status says the diagram is unavailable, and the scheduler does not spin (Task 4).
5. **The cap is reached while four pages are in flight.** All four merge and the final count is reported. No new request is issued afterwards, including on zoom-out or pan (Tasks 2 and 6).

---

## Increment 1 — Expand on open

### Task 1 — Exploration store

**Files** Create `runtime/RuntimeKnowledge.Web/Services/GraphExploration.cs`. Test `runtime/RuntimeKnowledge.Tests/GraphExplorationTests.cs`.

**Interfaces**
- Produces `enum NodeExpansion { Unexpanded, Expanding, Expanded, Busy, Failed }`.
- Produces `sealed class GraphExploration(PublishedKey entry, string direction, long generation)` with:
  - read-only `Nodes`, `Edges`, `RelevantGaps` and `OtherGaps`, of the same types `GraphNeighbourhood` exposes today;
  - `string? SnapshotId`, `bool OutOfDate`, `IReadOnlyDictionary<PublishedKey, NodeExpansion> Expansion` and `IReadOnlyDictionary<PublishedKey, string> BusyCursors`;
  - `MergeResult Merge(PublishedKey expanded, TraversalResult page)`, where `MergeResult` is `Merged`, `SnapshotChanged` or `Ignored`;
  - `void MarkExpanding(PublishedKey)`, `void MarkFailed(PublishedKey)` and `void MarkOutOfDate()`;
  - `IReadOnlyDictionary<PublishedKey, int> HopDistances(PublishedKey focus)`, computed breadth-first over loaded edges in either direction;
  - `IEnumerable<GraphEdge> DirectEdges(PublishedKey focus)`.
- Edge identities use the existing rules: `r:{runtimeId:D}` for runtime edges and `p:{WorkspaceLinks.Encode(key)}` for published ones.

- [ ] Write `GraphExplorationTests`:
  - merging the entry's page sets the expansion states, and a `NextCursor` makes the node `Busy` with its cursor kept;
  - a node reached from two pages appears once, and parallel same-label edges stay distinct;
  - a page with a different `SnapshotId` returns `SnapshotChanged` and changes nothing;
  - `HopDistances` from a non-entry focus is correct over a loaded chain;
  - `DirectEdges` returns only the focus's edges;
  - gap scoping matches `GraphNeighbourhoodTests`.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter GraphExplorationTests`. Expect a compile failure: `GraphExploration` is missing.
- [ ] Implement `GraphExploration`, moving the identity and gap-scoping logic from `GraphNeighbourhood` without changing its rules.
- [ ] Run the filter. Expect a pass.
- [ ] Commit `feat: add exploration store for wide graph view` and push.

### Task 2 — Expansion scheduler and configuration

**Files** Create `runtime/RuntimeKnowledge.Web/Services/GraphExpansionScheduler.cs` and `Services/GraphExpansionOptions.cs`. Modify `Program.cs` and `wwwroot/appsettings.json`. Test `runtime/RuntimeKnowledge.Tests/GraphExpansionSchedulerTests.cs`.

**Interfaces**
- Consumes `GraphExploration` from Task 1.
- Produces `sealed record GraphExpansionOptions(int LoadedNodeCap = 1500, int Concurrency = 4)`, bound from `GraphExpansion` and registered as a singleton. Missing, nonnumeric and non-positive values fall back to the field default. Clamp concurrency above four to four.
- Produces `enum ExpansionStop { None, Covered, AllReachable, CapReached, Failed, OutOfDate }`.
- Produces `sealed class GraphExpansionScheduler`:
  - constructed with `(GraphExpansionOptions, Func<TraversalRequest, CancellationToken, Task<TraversalResult>> fetch)`;
  - `Task Start(GraphExploration exploration, PublishedKey focus)`;
  - `void SetFocus(PublishedKey focus)`;
  - `Task OfferCandidates(long generation, long revision, IReadOnlyCollection<PublishedKey> insideArea, bool fullyDrawn)`;
  - `Task Retry()`, `Task LoadMore(PublishedKey node)` and `void Cancel()`; manual paging remains available at the soft cap;
  - `event Action<ExpansionStop>? Changed`;
  - `bool Running` and `ExpansionStop Stop`.
- Selection order: unexpanded candidates inside the area, by `HopDistances(focus)` ascending, then by first-seen order.

- [ ] Write `GraphExpansionSchedulerTests` with a fake `fetch` that releases each request on demand:
  - never more than 4 requests in flight;
  - nearest hop first;
  - each request is `maxDepth 1` with `includeUnavailable false` and the exploration's direction;
  - a busy node's cursor is never requested;
  - with no candidates left inside the area the stop is `Covered`, and with no unexpanded nodes at all it is `AllReachable`;
  - reaching 1,500 stops new requests, all in-flight pages merge, and the stop is `CapReached`;
  - a thrown `WorkspaceApiException` marks the node `Failed` and pauses with `Failed`, and `Retry()` re-requests it;
  - a snapshot change stops with `OutOfDate`;
  - completions for an older generation are dropped;
  - options of 0 fall back to the defaults.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter GraphExpansionSchedulerTests`. Expect a compile failure.
- [ ] Implement the scheduler and options, bind them in `Program.cs`, and add `"GraphExpansion": { "LoadedNodeCap": 1500, "Concurrency": 4 }` to `appsettings.json`.
- [ ] Run the filter. Expect a pass.
- [ ] Commit `feat: schedule one-hop expansion inside the expansion area` and push.

### Task 3 — Neighbour-anchored placement and area candidates

**Files** Modify `runtime/RuntimeKnowledge.Web/wwwroot/graph-diagram.mjs` and `wwwroot/workspace.css` (busy badge). Test `test/graph-explorer-renderer.test.mjs`.

**Interfaces**
- Produces `export function placeBeside(newNodes, edges, positions, occupancy)`:
  - `newNodes` is a list of ids, `edges` a list of `{ source, target }`, `positions` an id-to-`{ x, y }` map, and `occupancy` a `Set` of grid-cell keys;
  - it returns new `positions` and `occupancy` without changing any existing entry;
  - it uses ring slots around the anchor nearest the direction away from the anchor's own anchor, with ring spacing 180 and a grid cell of 140.
- Produces `export function expansionArea(extent)`, which takes `{ x1, y1, w, h }` and returns the extent grown by `w` on the left and right and by `h` above and below.
- Produces `export function insideArea(area, positions, ids)`, which returns the ids whose positions are inside the area.
- `mount` gains `render(model)` with incremental adds of at most 60 elements per animation frame. Each node in `model` carries `expansion` and `busy`, and edges carry `parallel`.
- After each batch it calls back `dotNetCallbacks.invokeMethodAsync('ExpansionCandidates', generation, revision, ids, fullyDrawn)`.
- Edges with no parallel twin use `curve-style: straight`, and parallel ones keep `bezier`.
- A busy node shows the class `busy`, and tapping its badge calls `LoadMoreForNode(id)`.
- Remove `placeNeighbours`; its tests move to `placeBeside`.

- [ ] Write the renderer tests:
  - existing positions are unchanged after `placeBeside`;
  - no two placed nodes share a grid cell over a 200-node tree;
  - placement is deterministic for the same input;
  - `expansionArea` gives 9 times the area;
  - `insideArea` filters correctly;
  - edges without a twin are straight, and parallel same-label edges are bezier and distinct;
  - in a headless Cytoscape graph, re-rendering with more nodes does not move existing nodes.
- [ ] Run `node --test test/graph-explorer-renderer.test.mjs`. Expect the new exports to be missing.
- [ ] Implement it.
- [ ] Run the test. Expect a pass.
- [ ] Commit `feat: place new graph nodes beside placed neighbours` and push.

### Task 4 — Wire the explorer to the exploration and scheduler

**Files** Modify `runtime/RuntimeKnowledge.Web/Pages/GraphExplorer.razor`, `Components/GraphDiagram.razor`, `Components/GraphNeighbourList.razor` and `Components/GraphInspector.razor`. Delete `Services/GraphNeighbourhood.cs` and `runtime/RuntimeKnowledge.Tests/GraphNeighbourhoodTests.cs`, whose cases now live in `GraphExplorationTests`. Test `runtime/RuntimeKnowledge.Tests/GraphExplorerExpansionTests.cs`, and update `GraphExplorerNavigationTests.cs`, `GraphExplorerContributionTests.cs` and `GraphTestContext.cs`.

**Interfaces**
- Consumes Tasks 1–3.
- `GraphNeighbourList` and `GraphInspector` take `GraphExploration Exploration` and the current focus. The list renders `DirectEdges(focus)`.
- `GraphDiagram` exposes `[JSInvokable] ExpansionCandidates(long generation, long revision, string[] ids, bool fullyDrawn)` and `[JSInvokable] LoadMoreForNode(string id)`.
- The status region is `<p role="status" aria-live="polite" data-graph-expansion>`. Its text for each stop state is:
  - running: "Filling in the graph…"
  - `Covered`: "The visible area is loaded. Zoom out or pan to see more."
  - `AllReachable`: "Everything reachable from here is loaded."
  - `CapReached`: "The graph has reached its size limit."
  - `Failed`: "Some of the graph could not be loaded.", with **Retry**
  - `OutOfDate`: "These graph results have changed.", with **Reload**
  - diagram unavailable: "The diagram is unavailable. Use the list of connections."
- A direction change, **Reload** or a successful save starts a new exploration with a new generation (U15).
- For now, **Follow** starts a new exploration at the followed node and **Back** reloads the previous entry. Increment 3 replaces this.

- [ ] Write `GraphExplorerExpansionTests` in bUnit with a fake API and the `GraphTestContext` diagram module:
  - open draws the entry's first page before any second request completes;
  - after candidates are offered, a second-hop request is sent with no click;
  - the status text for each stop state appears in a `role="status"` element;
  - **Retry** and **Reload** work;
  - a busy node's **Load more** sends its cursor and keeps focus;
  - a direction change drops a late completion;
  - with the diagram unavailable, the list shows the first page and the unavailable message, and no further request is sent.
- [ ] Update `GraphExplorerNavigationTests` and `GraphExplorerContributionTests` to construct views through `GraphExploration`, keeping their existing assertions on details, contributions and parallel edges.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter "GraphExplorer|GraphInspector"`. Expect the new tests to fail.
- [ ] Implement it.
- [ ] Run the filter, then run the whole `dotnet test runtime/RuntimeKnowledge.Tests`. Expect all to pass.
- [ ] Commit `feat: expand the graph explorer automatically on open` and push.

### Task 5 — Browser regression for expand on open

**Files** Create `deploy/workspace/graph-regression/expansion.mjs`. Modify `deploy/workspace/graph-regression/run.mjs` and `navigation.mjs`, where earlier cases asserting a one-hop-only view now assert their unchanged intent against the wide view.

**Interfaces**
- Produces the cases `e1` (B1, B2, B3), `e4` (B4) and `e9` (B9), registered in `run.mjs` and selectable with `--case E1` and so on.

- [ ] Add the cases against the Order Fulfilment fixture:
  - from **Order processing**, a node two hops away appears with no click, and the status reaches a stop message;
  - first-page node positions are equal before and after the stop;
  - a node with more than 100 relationships shows the busy badge, which loads its next page.
- [ ] Adjust the existing navigation cases that counted visible nodes for a one-hop view, so they count the focus's neighbour list entries instead.
- [ ] Run `node deploy/workspace/graph-regression/run.mjs` against a local workspace with `--case E1 --case E4 --case E9` and the existing cases. Expect all to pass.
- [ ] Commit `test: cover expand-on-open in the graph regression suite` and push.

**Increment 1 boundary.** CI is green and the build is deployable. Post the increment handoff and stop.

## Increment 2 — Follow the view

### Task 6 — Resume on zoom-out and pan, never refetch

**Files** Modify `wwwroot/graph-diagram.mjs`, `Components/GraphDiagram.razor` and `Services/GraphExpansionScheduler.cs`. Tests `test/graph-explorer-renderer.test.mjs` and `runtime/RuntimeKnowledge.Tests/GraphExpansionSchedulerTests.cs`.

**Interfaces**
- Produces `export function settle(callback, delayMs = 250)`, a debouncer over `viewport` events. It reports candidates once the viewport has settled, and only the ids whose state is `Unexpanded`.
- `OfferCandidates` restarts a scheduler stopped as `Covered`. It never restarts `CapReached`, `OutOfDate` or `Failed`.

- [ ] Write the tests:
  - a burst of viewport events calls back once after the delay;
  - after `Covered`, new candidates restart expansion;
  - after `CapReached`, new candidates issue no request (Review focus 5);
  - candidates that are all already expanded issue no request, which is the zoom-in case (B8).
- [ ] Run both test commands. Expect failures.
- [ ] Implement it.
- [ ] Run them. Expect a pass.
- [ ] Commit `feat: resume graph expansion when the reader zooms out or pans` and push.

### Task 7 — Browser regression for zoom and pan

**Files** Modify `deploy/workspace/graph-regression/expansion.mjs` and `run.mjs`.

- [ ] Add the cases:
  - `e6`: after a stop, zooming out produces new traversal requests and more nodes;
  - `e7`: panning to an edge, then pausing, produces new requests for nodes now inside the area;
  - `e8`: zooming in and panning back produce no traversal requests, counted from Playwright's request log.
- [ ] Run them. Expect a pass.
- [ ] Commit `test: cover zoom and pan expansion in the graph regression suite` and push.

**Increment 2 boundary.** Post the handoff and stop.

## Increment 3 — Fly to a node

### Task 8 — Follow by flying, Back over a shared exploration

**Files** Modify `Pages/GraphExplorer.razor`, `Components/GraphDiagram.razor`, `Components/GraphNeighbourList.razor` and `wwwroot/graph-diagram.mjs`. Test `runtime/RuntimeKnowledge.Tests/GraphExplorerNavigationTests.cs` and `test/graph-explorer-renderer.test.mjs`.

**Interfaces**
- Produces `sealed record BackEntry(PublishedKey Focus, string Direction, long Generation, GraphDiagram.GraphViewport Viewport, string? SelectedId)`.
- The diagram adds `flyTo(id)`, which animates the view to centre on that node without changing any position, and `captureViewport()`, which now returns pan and zoom only.
- **Follow** pushes a `BackEntry`, calls `SetFocus` and `flyTo`, and keeps the exploration.
- **Back** works two ways:
  - if the entry's generation is current, restore the focus, viewport and selection with no fetch;
  - otherwise start a new exploration at the entry's focus and direction, fit the view to the focus, and show "The view was reloaded."
- Selecting a node or edge opens the inspector and changes nothing else.

- [ ] Write the tests:
  - follow keeps every loaded node and sends no traversal request for nodes already expanded;
  - Back within the generation restores the focus and viewport with zero requests;
  - Back across a direction change reloads and shows the message;
  - select leaves the focus, viewport and node count unchanged;
  - the neighbour list follow flies;
  - `flyTo` changes pan but no node position.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter GraphExplorerNavigationTests` and `node --test test/graph-explorer-renderer.test.mjs`. Expect failures.
- [ ] Implement it.
- [ ] Run them. Expect a pass.
- [ ] Commit `feat: fly to followed nodes and keep the loaded graph` and push.

### Task 9 — Browser regression for flying and the keyboard route

**Files** Modify `deploy/workspace/graph-regression/expansion.mjs`, `navigation.mjs` and `run.mjs`.

- [ ] Add the cases:
  - `e14`: select leaves the view unchanged;
  - `e17`: keyboard-only, open the neighbour list, follow, and Back;
  - `e19`: follow a third-hop node, Back with no requests, then change direction and Back again to see the reload message.
- [ ] Update the existing Back and keyboard cases in `navigation.mjs` to the fly behaviour.
- [ ] Run them. Expect a pass.
- [ ] Commit `test: cover fly navigation in the graph regression suite` and push.

**Increment 3 boundary.** Post the handoff and stop.

## Increment 4 — Measure for acceptance

### Task 10 — Browser metrics

**Files** Modify `wwwroot/graph-diagram.mjs`. Test `test/graph-explorer-renderer.test.mjs`.

**Interfaces**
- Produces `window.__graphMetrics`, a read-only object with:
  - `firstViewMs` and `expansionStoppedMs`, from `performance.mark` entries `graph:open`, `graph:first-view` and `graph:expansion-stopped`;
  - `longestInputGapMs`, the largest time between a `wheel` or `pointermove` during a drag and the next `requestAnimationFrame`;
  - `loadedNodes`, `stopReason` and `firstPagePositions`.
- Blazor calls `diagram.noteStop(reason)` when the scheduler stops.

- [ ] Write a test that drives the metrics functions with a fake clock, and asserts that each field updates and that the object holds no labels or record content.
- [ ] Run the test. Expect a failure.
- [ ] Implement it.
- [ ] Run the test. Expect a pass.
- [ ] Commit `feat: expose graph expansion metrics for acceptance` and push.

### Task 11 — Reference large fixture

**Files** Create `deploy/workspace/graph-regression/seed-large-graph-fixture.mjs`. Test `test/large-graph-fixture.test.mjs`. Modify `deploy/workspace/run-home-lab-graph-regression.ps1` to add `-LargeGraph`, which builds the large fixture into its own fixture root and manifest so the Order Fulfilment assertions are untouched.

**Interfaces**
- Produces the CLI `node deploy/workspace/graph-regression/seed-large-graph-fixture.mjs <checkouts> <bundle> [--seed N]`, which prints the manifest digest as `seed-fixture.mjs` does.
- The generated source `synthetic-landscape` has:
  - a start graph node `landscape:Start`;
  - at least 2,000 graph nodes reachable outgoing from it;
  - 3 hubs with 150 outgoing relationships each;
  - a disconnected island of 50 graph nodes.

- [ ] Write the test: generation with the same seed gives byte-identical Turtle and manifest; breadth-first from `Start` reaches at least 2,000 other nodes; three nodes have more than 100 relationships; the island is unreachable.
- [ ] Run `node --test test/large-graph-fixture.test.mjs`. Expect a failure.
- [ ] Implement it, reusing the bundle-building calls from `seed-fixture.mjs`.
- [ ] Run the test. Expect a pass.
- [ ] Commit `test: add deterministic large graph fixture` and push.

### Task 12 — Expansion measurement run

**Files** Create `deploy/workspace/graph-regression/measure.mjs`. Modify `run.mjs` to add `--measure`, which writes `expansion-report.json` to `--evidence-dir`.

**Interfaces**
- Consumes `window.__graphMetrics` (Task 10) and the large fixture (Task 11).
- Produces a report with `firstViewMs`, `expansionStoppedMs`, `longestInputGapMs`, `finalLoadedNodes`, `cap`, `heapUsedBytes`, `stopReason`, `uncoveredNodesInArea` and `cellsWithLoadedNodes` (0–9). It also includes `positionsUnchanged`.

- [ ] Add the measurement case:
  - open `landscape:Start`, wait for the stop, and assert `uncoveredNodesInArea === 0` (Q9);
  - zoom out until `stopReason === 'CapReached'`, then assert `finalLoadedNodes >= 1500`, at most 4 pages over (Q10), and no request after the stop;
  - script ten pans and zooms during expansion, then assert `longestInputGapMs <= 500` (Q2);
  - assert `positionsUnchanged` (Q6);
  - record the times as reported values only (Q1).
- [ ] Run it against a local workspace with the large fixture. Expect a pass and a report.
- [ ] Commit `test: measure graph expansion on the large fixture` and push.

### Task 13 — False-click tasks and baseline

**Files** Create `deploy/workspace/graph-regression/false-click-tasks.json`, `false-clicks.mjs` and `false-click-baseline.json`. Modify `run.mjs` to add `--false-clicks`.

**Interfaces**
- The task file holds at least four tasks on the Order Fulfilment fixture (Q5). Each has `id`, `reader` (`business` or `technical`), `start`, `target`, `shortestPath` (2 or 3) and the visible label used to find the target.
- The runner reports, per task, `follows`, `backs`, `excess = max(0, follows + backs - shortestPath)` and `reachedTarget`, plus the difference from the baseline.
- The baseline file records `commit` (the verified app revision of the last pre-feature build) and each task's counts.

- [ ] Write the task set with at least two tasks per reader.
- [ ] Measure the baseline once against the pre-feature build, recording its deployed commit, with the runner's `--baseline` mode. Commit the result with that commit hash.
- [ ] Add the wide-view run, which identifies each target by label, zooms to it, then opens its details (B16), and reports counts against the baseline (B15). Its only pass condition is that every task reaches its target.
- [ ] Run it. Expect a pass and a report.
- [ ] Commit `test: report false clicks against the door-to-door baseline` and push.

**Increment 4 boundary.** Post the handoff and stop.

## Increment 5 — Level of detail

### Task 14 — Hide labels too small to read

**Files** Modify `wwwroot/graph-diagram.mjs` and `deploy/workspace/graph-regression/expansion.mjs`. Test `test/graph-explorer-renderer.test.mjs`.

- [ ] Write the tests:
  - the node and edge styles carry `min-zoomed-font-size: 8`;
  - the browser case `e11` zooms to the minimum, finds nodes still selectable and the neighbour list still present, then zooms back and sees labels;
  - the matching fixture run meets Q2 and reports the change in `longestInputGapMs` from Task 12.
- [ ] Run them. Expect failures.
- [ ] Implement it.
- [ ] Run them. Expect a pass.
- [ ] Commit `feat: hide graph labels too small to read` and push.

**Increment 5 boundary.** Post the final handoff to the user persona.

## Amendment A1 — Incremental diagram updates

User acceptance pushed back on the build ([#282](https://github.com/jamiemitchellconsultants/division-ontology/issues/282)): the deployed large-fixture run recorded a 702 ms input-to-frame gap against Q2's 500 ms limit, while the Mac passed at about 260 ms. Local diagnosis on 3 December 2026 isolated the cause. Adding 300 ms of network latency lowered the gap to 125 ms. Slowing the CPU 4× raised it to 1,305 ms. The long frames were main-thread work that grew with the loaded graph: on every revision `GraphDiagram` rebuilt and sent the whole model (1.3 MB of JSON at 1,500 nodes), the renderer re-applied data and classes to every element, and each candidate report re-encoded every loaded node id. The deployed browser runs on a slower Windows host, so the same work crossed the limit there.

### Task 15 — Attribute long frames in the acceptance harness

**Files** Modify `deploy/workspace/graph-regression/measure-run.mjs`.

- [ ] Add opt-in `GRAPH_MEASURE_CPU_THROTTLE` and `GRAPH_MEASURE_LATENCY_MS` emulation to the cap sample, and record long animation frames of 100 ms or more with their scripts in `expansion-report.json` under `diagnostics`.
- [ ] Commit `test: attribute long frames in the graph expansion measurement` and push.

### Task 16 — Send the diagram only what changed

**Files** Modify `Services/GraphExploration.cs`, `Components/GraphDiagram.razor` and `wwwroot/graph-diagram.mjs`. Test `GraphDiagramUpdateTests.cs` and `test/graph-explorer-renderer.test.mjs`.

- [ ] Write the tests: after the first render only new and changed nodes and edges are sent; a second edge between the same nodes resends the first as parallel; candidate ids map back to keys; the renderer keeps earlier elements, moves the focus and selection markers, and draws an edge once its late endpoint arrives.
- [ ] Run them. Expect failures.
- [ ] Implement: the exploration keeps an append-only change log; `GraphDiagram` caches node ids both ways and sends new arrivals, changed nodes and new edges; the renderer treats each render as upserts into the exploration it keeps until the generation changes.
- [ ] Run them, the full JS suite and the graph .NET tests. Expect a pass. Rerun the large-fixture measurement unthrottled and at 4× CPU and check Q2.
- [ ] Commit `fix: send the graph diagram only what changed` and push.

**Amendment boundary.** Post the handoff to the user persona to rerun the deployed Q2 measurement.

