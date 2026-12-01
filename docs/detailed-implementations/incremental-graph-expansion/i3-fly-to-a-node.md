---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 3. Follow a node and restore the view

Deliver B14, B17 and B19 after increment 2. Use the same exploration across a follow. Keep history lightweight enough that an old generation can be collected.

## Task 8 — Fly, inspect and restore

- [ ] In `runtime/RuntimeKnowledge.Tests/GraphExplorerNavigationTests.cs` adapt the existing Back test with its fake module, selected edge and saved viewport. Keep the two distinct sources labelled Order. Drive Follow from both a native neighbour action and a rendered node. Add the following checks around the existing action sequence.

```csharp
var savedViewport = new GraphDiagram.GraphViewport(new(30, 50), 1.75);
diagram.Setup<GraphDiagram.GraphViewport>("captureViewport").SetResult(savedViewport);
graph.Find("button[data-graph-follow]").Click();
graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
Assert.Equal(WorkspaceLinks.GraphNodeId(Warehouse),
    Assert.Single(diagram.VerifyInvoke("flyTo").Arguments));
var beforeBack = api.Requests.ToArray();
Button(graph, "Back").Click();
graph.WaitForAssertion(() => Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent));
Assert.Equal(beforeBack, api.Requests.ToArray());
Assert.Equal(savedViewport, Assert.Single(diagram.VerifyInvoke("restoreViewport").Arguments));
```

  Also compare the selected ID, open inspector, direction and neighbour rows. Simulate a delayed settled event after restore and verify zero additional reads. Exercise Back to an older generation after direction change, explicit Reload and successful save. Expect a fresh one-hop page for the **old** focus/direction, fitted viewport and reload notice in each case. After selecting a distant node or edge verify the details request names its real identity and no pan, fly or traversal was caused by selection.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter 'GraphExplorerNavigation|GraphExplorerContribution|GraphInspector'` and the renderer tests. Expect a missing fly call or an extra request. In `GraphExplorer.razor` replace the temporary full reload on Follow with BackEntry(focus, direction, generation, viewport, selection). Keep the small flags needed for an open inspector or list focus. Capture viewport before mutating focus, guard late captures by generation and navigation intent, push once, and reprioritise the scheduler around the new focus. List only the current focus's direct edges in the chosen direction. If the diagram is unavailable, native Follow still loads the new focus's direct page once if needed.
- [ ] In `GraphDiagram.razor` and `wwwroot/graph-diagram.mjs` add flyTo(id) and store pan/zoom only in GraphViewport. Change focus styling independently of layout. Animate pan to centre the target at the existing zoom; do not change model coordinates. When a reader follows before an arriving node has drawn, complete the fly after that node's frame. A later navigation cancels an older animation. Only the final viewport offers new candidates. Same-generation Back restores focus, selection and viewport and suppresses expansion triggered by that programmatic restore, including its delayed callback. Subsequent reader gestures still resume expansion. Cross-generation Back creates a fresh store and fits its first page. Test with headless Cytoscape that a focus change preserves every model coordinate.
- [ ] Run the focused suites to green. Keep the existing neighbour list focus management in GraphNeighbourList.razor. Inspect the staged diff, commit `feat: fly to followed nodes and keep the loaded graph` and push.

## Task 9 — Browser navigation regressions

- [ ] Extend expansion.mjs, navigation.mjs and the run.mjs case map with E14, E17 and E19. Use the real Order Fulfilment fixture. For E14 wait for expansion to stop, click a non-focus element via its rendered position, and compare pan, zoom, loaded IDs and heading before and after opening details. Verify the selected published key in the details region. Keep the evidence assertions in B6.
- [ ] E17 tabs into the graph neighbours region, opens a direct connection by keyboard, follows and activates Back. Assert the heading, announced focus, restored selection and keyboard target. An indirect displayed node has no row in the original focus's list. In E19 fly to the third-hop external node from Order processing with a diagram follow, wait for settle, then Back. Compare the saved viewport and all traversal start/cursor pairs from immediately before Back through its settled report. Repeat with a direction change between Follow and Back; assert a new traversal for the old direction and the reload notice.
- [ ] Update older B2/B3/B4/B5 navigation assumptions that followed nodes always request fresh pages. For temporary failures inject a failure into an actual outstanding expansion or cross-generation reload. Keep their original permissions, keyboard and recovery coverage. Update the home-lab selector. Run the local runner with `--case E14 --case E17 --case E19` first on increment 2 (expect Back/fly mismatch) then on Task 8 (all pass), followed by the full existing suite with fixture-write permission. Review, commit `test: cover fly navigation in the graph regression suite` and push. Check CI, post the increment handoff and stop.
