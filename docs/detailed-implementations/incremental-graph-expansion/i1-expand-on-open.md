---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 1. Expand from the search result

Deliver B1, B2, B3, B4, B9, B10, B12 and B18. The [overview](../../superpowers/plans/incremental-graph-expansion/plan.md) gives the signatures and status text. Use the current graph route, read permission and traversal endpoint. The deployable result is a progressively drawn graph with a working HTML route through its connections.

## Task 1 — Accumulate one exploration

- [ ] Add `runtime/RuntimeKnowledge.Tests/GraphExplorationTests.cs`. Start by porting the page builders and every identity, cursor, truncation and gap case in `GraphNeighbourhoodTests.cs`; keep the original suite passing until Task 4 switches the page. Add this independent xUnit test to exercise the new contract.

```csharp
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public class ExplorationIdentityTests
{
    [Fact]
    public void AContinuationBelongsToItsNodeAndSnapshot()
    {
        var a = new PublishedKey("fixture/x", "node", "urn:a");
        var b = a with { Identifier = "urn:b" };
        TraversalEntity Entity(PublishedKey key) => new(key, "Order",
            new Provenance(key, "commit", "s1", null, []), true, ContributionPage.Empty);
        var edge = new TraversalStep(a with { Kind = "assertion", Identifier = "urn:e" },
            null, a, b, "contains", "outgoing", "published", null);
        var page = new TraversalResult("s1", [new TraversalPath([edge])], [],
            true, [Entity(a), Entity(b)], "opaque");
        var graph = new GraphExploration(a, "both", 17);
        graph.MarkExpanding(a);
        Assert.Equal(MergeResult.Merged, graph.Merge(a, page));
        Assert.Equal("opaque", graph.BusyCursors[a]);
        Assert.Equal(NodeExpansion.Unexpanded, graph.Expansion[b]);
        Assert.Equal(1, graph.HopDistances(b)[a]);
        Assert.Single(graph.DirectEdges(b));
        graph.MarkExpanding(b);
        Assert.Equal(MergeResult.SnapshotChanged, graph.Merge(b, page with { SnapshotId = "s2" }));
        Assert.Equal("s1", graph.SnapshotId);
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Equal("opaque", graph.BusyCursors[a]);
    }
}
```

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter Exploration`. Expect missing store types. Create `RuntimeKnowledge.Web/Services/GraphExploration.cs` under `runtime/`. Merge by full published key or stable edge ID, consulting adjacency lists in both directions for focus distances. For a self-loop return one direct edge. Preserve origin, provenance and original endpoints. Derive incoming/outgoing display relative to the **current** focus. Recompute gap scope when new nodes arrive. Keep per-node truncation even when there is no continuation.
- [ ] Seed the entry's expansion state before its first page. Register unseen nodes in arrival order. Changing a cursor or node state increments a render revision even when the page contains zero edges. Reject snapshot mismatch before altering graph content. Only an accepted merge clears/replaces the expanded node's cursor. Re-run the filter, review the staged files, commit `feat: add exploration store for wide graph view` and push.

## Task 2 — Schedule one-hop reads

- [ ] In `runtime/RuntimeKnowledge.Tests/GraphExpansionSchedulerTests.cs` use the Task 1 page factory and a fake fetch that enqueues each request together with a `TaskCompletionSource<TraversalResult>` created with `RunContinuationsAsynchronously`. Release replies from the test, using signals for request arrival. Test the scheduler through Start, OfferCandidates, Retry, LoadMore and Cancel. Use the following release sequences.

| Setup and action | Observable result |
| --- | --- |
| Start at A, outgoing, generation 1. Return A→B,C,D,E,F. Offer all five. Hold all replies. | Exactly B,C,D,E start in first-seen order. Each request equals `new TraversalRequest(start,"outgoing",1,false)`. Duplicate offers issue zero extra reads. |
| Release B→G, then offer G,F while three reads remain pending. | F starts before G because it is closer to A. Ties use arrival order. A node seen through another parent is requested once. |
| Use cap 7 with those six loaded nodes. B adds G as the seventh. Release C,D,E in reverse order with unique neighbours. | Stop issuing reads at seven. Keep all three full replies. Final count is ten. F and G were never requested. Subsequent pan offers cannot restart the pump. |
| B returns an empty page with cursor c1. Drain the remaining siblings with no cursor. Manually load B twice before releasing c1. | One request for B,c1. Cursor-bearing nodes stay busy until manual completion. With busy tails and no eligible nodes report Covered. Report AllReachable only when no unknown frontier or continuation remains. |
| Fail two pending requests with HTTP 503, then complete a sibling successfully. Retry. | Keep the successful page, retain each failed operation and exact cursor. Resume each failed operation once within the concurrency limit. A second Retry while running has no effect. |
| Start generation 2 during generation 1's pending requests. Complete old requests with success and failure despite cancellation. Return an s2 page inside an s1 exploration, or HTTP 409 staleCursor on manual paging. | Old replies cannot mutate the new graph or its status. Mismatch pauses current generation as OutOfDate without merging. Reload is offered. |
| Read missing, nonnumeric, zero, negative and valid config values. | Defaults are 1500 and 4. Positive cap values are respected. Concurrency 1–4 is respected and larger values are clamped to four. |

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter GraphExpansionSchedulerTests`. Expect the missing scheduler. Create `GraphExpansionScheduler.cs` and `GraphExpansionOptions.cs` beside the store, register options in the web `Program.cs`, and add the defaults to public `wwwroot/appsettings.json`. Check existing web packaging/config writers retain defaults or permit overrides when replacing that file.
- [ ] Reserve a slot and mark the node Expanding **before** awaiting fetch. On completion compare the captured generation, merge, notify the page, and refill from the latest geometry. Only announce a geometry stop after the renderer acknowledges the latest placement revision and outstanding reads finish. Carry generation and revision on geometry reports. Empty reports for older frames cannot declare coverage. Start and Retry must work before any geometry exists. Explicit `Task LoadMore(PublishedKey node)` uses the retained cursor, shares the concurrency limit and remains available at the soft cap. Guard double activation, preserve the cursor on failure, and keep stale/cancelled requests out of retry. A cap stops automatic dispatch immediately even while drain is pending.
- [ ] Re-run the filter. Review staged changes, commit `feat: schedule one-hop expansion inside the expansion area` and push.

## Task 3 — Place and draw arrivals

- [ ] Extend `test/graph-explorer-renderer.test.mjs` first. Keep the vendor hash, changed-edge-endpoints and input action tests. Add the following Node test, and run the file with `node --test test/graph-explorer-renderer.test.mjs`. Expect missing exports.

```js
test('places siblings deterministically without moving their parent', async () => {
  const {placeBeside, expansionArea, insideArea} = await import(new URL('graph-diagram.mjs', web));
  const root = {a: {x: 0, y: 0}};
  const ids = Array.from({length: 200}, (_, i) => 'child-' + i);
  const edges = ids.map(target => ({source: 'a', target}));
  const place = () => placeBeside(ids, edges, root, new Set(['0,0']));
  const {positions, occupancy} = place();
  assert.deepEqual(positions, place().positions);
  assert.equal(occupancy.size, 201);
  assert.deepEqual(positions.a, {x: 0, y: 0});
  assert.equal(Object.keys(root).length, 1);
  const area = expansionArea({x1: 0, y1: 0, w: 10, h: 20});
  assert.deepEqual(area, {x1: -10, y1: -20, x2: 20, y2: 40});
  assert.deepEqual(insideArea(area, {a: root.a, b: {x: 21, y: 0}}, ['a','b']), ['a']);
});
```

- [ ] In `wwwroot/graph-diagram.mjs` start the entry at (0,0). Pick the first incident placed neighbour in arrival order. Search rings with 8 × ring slots and spacing 180, starting with the outward ray from the anchor's parent (upward for root). Use floor(x/140),floor(y/140) as the occupancy key. Record the parent on first placement and retain it across batches. Delay a node whose anchor has yet to draw. Canonicalise unordered endpoint pairs to distinguish parallel or opposite-direction edges; update an already drawn twin when another arrives. Self-loops need a curved style.
- [ ] Test a fake frame queue with more than 60 elements, overlapping renders and a generation reset. Each frame adds at most 60 elements; wait for both endpoints before adding an edge. Merging a newer revision cannot lose queued nodes, move an existing node or fit the view again. Dispose cancels frames and suppresses pending interop. Test badge activation dispatches only the busy-node action. Keep the focus and selection actions on the node itself. Give the badge a distinct hit target (and style in `workspace.css`); exclude it from geometry and node counts.
- [ ] Support the existing model and callbacks until Task 4 supplies generation, revision and expansion states. On a wide model report all drawn unexpanded IDs in the inclusive expansion rectangle after each batch. Include whether the revision is fully drawn. Suppress repeated identical reports for unchanged state. Run the renderer tests to green, review, commit `feat: place new graph nodes beside placed neighbours` and push.

## Task 4 — Wire the explorer, list and inspector

- [ ] Extend the bUnit pattern in `GraphExplorerNavigationTests.cs` into `GraphExplorerExpansionTests.cs`. Reuse its ReadHandler, Json, Page, Button and Render helpers (make shared helpers accessible through GraphTestContext). Use the real component callback via the bUnit dispatcher, returning B only after asserting the first page is visible.

```csharp
var diagram = graph.FindComponent<GraphDiagram>();
await graph.InvokeAsync(() => diagram.Instance.ExpansionCandidates(
    generation, revision, new[] { WorkspaceLinks.GraphNodeId(Warehouse) }, true));
graph.WaitForAssertion(() => Assert.Contains(api.Requests,
    r => r.Start == Warehouse && r.MaxDepth == 1 && !r.IncludeUnavailable));
```

  Obtain generation and revision from the latest JS render invocation in the mounted test module. The callback acknowledges geometry and queues work, returning without waiting on held HTTP replies. Test first-page rendering, every status string in the overview, button Retry, stale Reload, cursor activation from a non-focus node, manual paging after reaching cap, and a delayed reply across direction change. With the failed module, assert one first-page request, an available list, an unavailable status and working Retry diagram. Keep invalid links, permission failures, saved contribution, focus return and truncated-without-cursor cases.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter 'GraphExplorer|GraphInspector'` to see the new cases fail. In `GraphExplorer.razor` own the exploration and scheduler, forward changes on Blazor's dispatcher, unsubscribe and cancel on disposal. Reset generation on route, direction, reload and successful save. Preserve existing error and session handling. Bind the polite expansion status and keep the focus's native Load more action. For other busy nodes offer a named keyboard-operable Load more action in their details as well as the diagram badge. If a direction change or reload fails, keep the last usable view and present the recovery action.
- [ ] In `GraphDiagram.razor` send generation/revision, capture focus separately, and check both before dispatching candidate and busy callbacks. Replace reference-equality render detection with revision, focus, selection and viewport checks. Fast updates during interop must eventually draw the newest revision. In `GraphNeighbourList.razor` show direct edges in the chosen direction. In `GraphInspector.razor` keep inspecting any loaded entity/edge and preserve evidence and editing. Retain GraphQuery and GraphEdge when retiring `GraphNeighbourhood.cs`; migrate its tests before removing them. Preserve access to all gaps, per-node truncated state and stable IDs. Until increment 3, Follow and Back start fresh explorations.
- [ ] Run the focused tests then the runtime suite in its configured test environment. Review, commit `feat: expand the graph explorer automatically on open` and push.

## Task 5 — Exercise open, placement and paging in a browser

- [ ] In `deploy/workspace/graph-regression/expansion.mjs` export e1, e4, e9 following navigation.mjs's `{origin, snapshot, login, stage, pass}` contract. Register uppercase IDs in run.mjs. E1 searches for Order processing and opens the matching source. Hold the second-hop response with Playwright routing, assert the first page is drawn and the status is filling, then release it and wait for Ecommerce (two hops). E4 records first-page **model** coordinates before release and compares them at stop. Read a copy through diagramFor(host) using the existing versioned module path. E9 uses the existing 105-relationship seed at fixture/ecommerce Order, verifies the exact cursor only appears on badge activation, and that focus and viewport stay fixed.
- [ ] Add E9 to both writes and paging sets; keep the ledger cleanup and fixture verification. Include the E IDs in the home-lab wrapper's case validator and classify read-only cases correctly. Update affected cases in navigation, paging and contributions to filter traversal waits by start/direction/cursor and to count focus rows. Preserve coverage of failures, cursor invalidation, saves and parallel edges. Run against the old build first and confirm E1 fails because no second hop arrives.
- [ ] Use the local runner command below with the retained Order Fulfilment snapshot, reader and manager accounts already supplied in the runner's environment. Re-run without case filters for the complete suite.

```sh
node deploy/workspace/graph-regression/run.mjs --local-origin "$GRAPH_ORIGIN" \
  --fixture-root "$FIXTURE_ROOT" --snapshot "$SNAPSHOT" --evidence-dir "$EVIDENCE_DIR" \
  --case E1 --case E4 --case E9 --allow-fixture-writes
```

- [ ] Require all selected cases and cleanup to pass. Review, commit `test: cover expand-on-open in the graph regression suite` and push. Check CI, record the tested revision and hand off increment 1 on #277. Stop before increment 2.
