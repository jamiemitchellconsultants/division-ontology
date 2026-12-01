---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 2. Expand after the viewport settles

Deliver B6, B7 and B8 on the existing build branch. Start from a green increment 1. The scheduler already consumes geometry after new elements are drawn. This increment adds geometry updates when the reader moves across the loaded graph.

## Task 6 — Debounce viewport movement and reopen a covered frontier

- [ ] Append this test to `test/graph-explorer-renderer.test.mjs`. The debounce handle is callable and has a cancel method. Test with the repository's Node test runner.

```js
test('a viewport burst reports only its last extent and disposal cancels a report', async t => {
  t.mock.timers.enable({apis: ['setTimeout']});
  const {settle} = await import(new URL('graph-diagram.mjs', web));
  const seen = [];
  const report = settle(value => seen.push(value), 250);
  report('first');
  t.mock.timers.tick(200);
  report('last');
  t.mock.timers.tick(249);
  assert.deepEqual(seen, []);
  t.mock.timers.tick(1);
  assert.deepEqual(seen, ['last']);
  report('after');
  report.cancel();
  t.mock.timers.tick(250);
  assert.deepEqual(seen, ['last']);
});
```

- [ ] Extend GraphExpansionSchedulerTests using increment 1's controlled fetch. Start A→B,C. Offer only B and let its final page complete. With C unexpanded outside the area, expect Covered. Offer C and complete it. Expect one C request and AllReachable. Re-offer A,B,C and assert the request log stays identical. Repeat after a temporary failure, stale generation, and cap stop; movement alone cannot resume those stops. For rapid pans offer C then D before a slot frees, and confirm dispatch reads the latest eligible set.
- [ ] Run `node --test test/graph-explorer-renderer.test.mjs` and `dotnet test runtime/RuntimeKnowledge.Tests --filter GraphExpansionSchedulerTests`. Expect a missing settle export or a missing resumed request.
- [ ] In `wwwroot/graph-diagram.mjs` subscribe to Cytoscape's viewport event. While moving, postpone dispatch based on newly exposed territory, including geometry from concurrent draw batches. On settle read the **current** extent, classify already placed nodes with insideArea, and notify GraphDiagram using the latest generation/revision. Continue in-flight merges. Cancel the pending report on disposal or generation replacement. Filtering by node state and IDs prevents duplicate fetches when returning to a previously covered area.
- [ ] In GraphDiagram.razor forward settled candidates to OfferCandidates. In GraphExpansionScheduler.cs permit a Covered stop to resume for new eligible nodes. Reuse its existing reservation, cap, stale and retry checks. Run both commands to green. Review the staged diff, commit `feat: resume graph expansion when the reader zooms out or pans` and push.

## Task 7 — Exercise zoom, pan and revisit

- [ ] Add e6, e7 and e8 to expansion.mjs and register them in run.mjs and the home-lab case selector. Use Playwright's request listener **before** the action. Record start key, direction and cursor for POST /api/traverse. Start each case in a fresh exploration. A small deterministic response graph may be supplied through page.route for these geometry tests: generate a branching tree with at least six levels under the authenticated fixture start, each page including both endpoints, unique edge keys and the pinned snapshot. This avoids depending on the standard fixture having an unexpanded fringe. Keep E1 and E9 against the real API.
- [ ] Use a fixed browser size and zoom. Wait for a Covered stop with an unexpanded node just outside the three-by-three area. Read its model position and convert the intended pan/zoom into actual mouse gestures on the canvas. E6 zooms out enough to admit the node. E7 instead pans in small steps to admit it; assert no request for it during movement and exactly one after settle. In E8 capture request identities, model coordinates and IDs after coverage, zoom in and pan back over a covered region, wait for the debounced report, then compare all three. Read the report revision or await the settled callback to distinguish silence from an assertion made too early.
- [ ] Run the local runner from increment 1 with `--case E6 --case E7 --case E8` (reader only). Demonstrate failures against increment 1, then pass against Task 6. Re-run E1/E4/E9 to exercise the shared callback. Review, commit `test: cover zoom and pan expansion in the graph regression suite` and push. After green CI post the handoff and stop before increment 3.
