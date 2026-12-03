---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 1. Move and hold

Deliver B1, B2, B4, B5 and B6, respecting Q3, Q4 and Q5. The [overview](../../superpowers/plans/rearrange-and-save-graph-layout/plan.md) gives the signatures and constants. This is browser-only. The deployable result is an explorer where readers drag, nudge or **Move** entities, and those entities stay put through expansion, follow, Back, direction changes, **Reload** and contribution saves.

## Task 1 — Layout memory

- [ ] Add `runtime/RuntimeKnowledge.Tests/LayoutMemoryTests.cs`:

```csharp
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public class LayoutMemoryTests
{
    private static readonly PublishedKey A = new("fixture/x", "node", "urn:a");
    private static readonly PublishedKey B = A with { Identifier = "urn:b" };

    [Fact]
    public void HoldReplaceResetAndUndo()
    {
        var memory = new LayoutMemory();
        var changes = 0;
        memory.Changed += () => changes++;
        memory.Hold([(A, new HeldPoint(1, 2)), (B, new HeldPoint(3, 4))]);
        memory.Hold([(A, new HeldPoint(5, 6))]);
        Assert.Equal(new HeldPoint(5, 6), memory.Held[A]);
        Assert.Equal(2, memory.Revision);
        memory.Replace([(B, new HeldPoint(7, 8))]);
        Assert.False(memory.Held.ContainsKey(A));
        memory.Reset();
        Assert.Empty(memory.Held);
        Assert.True(memory.CanUndoReset);
        memory.Reset();                       // a second reset keeps the first snapshot
        memory.UndoReset();
        Assert.Equal(new HeldPoint(7, 8), memory.Held[B]);
        Assert.False(memory.CanUndoReset);
        memory.Reset();
        memory.ForgetUndo();
        Assert.False(memory.CanUndoReset);
        Assert.Equal(6, changes);
    }
}
```

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter LayoutMemoryTests`. Expect missing types. Create `runtime/RuntimeKnowledge.Web/Services/LayoutMemory.cs`. `Revision` increments on every change that raises `Changed`. `Reset` with nothing held still records an empty snapshot. A second `Reset` while an undo is pending leaves the undo snapshot alone.
- [ ] Re-run, commit `feat: add layout memory for held graph positions` and push.

## Task 2 — Renderer holds and reports moves

- [ ] Extend `test/graph-explorer-renderer.test.mjs` with the existing `headlessRenderer` and `modelOf` helpers. Pass `moved: list => moves.push(list)` through a new `callbacks` option on `headlessRenderer` (add `callbacks = {}` to its options and spread it into the renderer's callbacks).

```js
test('a held node arrives at its held spot and placement goes around it', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']], { held: { b: { x: 900, y: 40 } } }));
    flush();
    assert.deepEqual(cy.getElementById('b').position(), { x: 900, y: 40 });
    const { cellKey } = await import(new URL('graph-diagram.mjs', web));
    assert.notEqual(cellKey(cy.getElementById('c').position()), cellKey({ x: 900, y: 40 }));
    renderer.render(modelOf(2, 1, ['a', 'b'], [['a', 'b']], { held: { b: { x: 900, y: 40 } } }));
    flush();
    assert.deepEqual(cy.getElementById('b').position(), { x: 900, y: 40 });   // new generation, same held spot
  } finally { renderer.dispose(); cy.destroy(); }
});
```

  Add these cases too:

  | Case | Expect |
  | --- | --- |
  | `holdNode(state, 'b', 0, 300)` after `b` and `d` were both held into the same cell | the old cell stays taken because `d` is still in it; the new cell is taken |
  | A `held` delta on a later revision for an already-drawn node | the node moves to the new spot and nothing else moves |
  | `cy.emit` of `dragfree` on node `b` after setting its position | `moved` receives `[[{ id: 'b', x, y }]]` |
  | `createGraphMetrics` with `drag` inputs 120 ms apart and a frame between them | `snapshot().longestDragGapMs === 120` |

- [ ] Run `node --test test/graph-explorer-renderer.test.mjs`. Expect failures. Export `cellKey`. Add `held` handling to `render`: on a new generation, keep the map; for each pending node with a held spot, add the node at that spot, take its cell, set `parents[id] = id` so it anchors outward, and skip `placeBeside`. Add `holdNode`, and the `dragfree` handler in both `createRenderer` (exposed as `renderer.bindDrag(cy)`) and `mount`. Set `autoungrabify: false`. Add `drag(at)` to `createGraphMetrics`, mirroring `input`.
- [ ] Re-run, commit `feat: draw held nodes where they were put and report drags` and push.

## Task 3 — Hold across explorations

- [ ] Add `runtime/RuntimeKnowledge.Tests/GraphExplorerHoldTests.cs`. Use `GraphTestContext.Create` and `GraphTestContext.SetupDiagram`, and capture every `render` invocation's model argument from the bUnit JS module setup. Use `GraphExplorerNavigationTests.ReadHandler` and `Page` for traversal.

  | Setup and action | Observable result |
  | --- | --- |
  | Render the explorer, then invoke `NodesMoved([new("n:<b>", 900, 40)])` on the `GraphDiagram` instance | The next render's `held` contains `n:<b>` at (900, 40) |
  | Then change direction to `incoming` | The first model of generation 2 has the full `held` map with `n:<b>` |
  | **Reload** with an unchanged focus | `captureViewport` is invoked before the read and `restoreViewport` after the first render of the new generation, and no fit happens |
  | Follow `c`, then **Back** without a reload | No new generation, and `held` is unchanged |
  | `NodesMoved` with an id that isn't a node | Nothing is held |

- [ ] Implement: `GraphExplorer` gets `private readonly LayoutMemory memory = new();`, and passes `Memory="memory"` to `GraphDiagram`. Add a `restartViewport` field, set in `Read` when `read.Kind is Direction or Reload` and the focus equals the current focus, and applied once after the new frame's first render. `GraphDiagram.Changes` adds `Held`: on a new generation, every entry keyed by node id; after that, entries whose `HeldPoint` differs from the last sent. Key ids with `WorkspaceLinks.GraphNodeId`.
- [ ] Run, commit `feat: keep held positions across explorations` and push.

## Task 4 — Move without dragging

- [ ] Node tests in the renderer suite: `diagram.moveBy` and `armMove` live on the object `mount` returns, so test them through new renderer methods `renderer.moveBy(id, dx, dy)` and `renderer.armMove(id)` / `renderer.tapBackground(position)` / `renderer.disarm()`, which `mount` forwards. Assert that `moved` receives the new spot, that a background tap after `armMove` places the node exactly at the tap position, and that `disarm` makes the next tap do nothing.
- [ ] In `GraphExplorerHoldTests`:

```csharp
[Theory]
[InlineData("ArrowRight", false, 10, 0)]
[InlineData("ArrowUp", true, 0, -50)]
public void ArrowKeysNudgeTheInspectedNode(string key, bool shift, double dx, double dy)
{
    // render, inspect node b, then:
    // graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift });
    // Assert the module received moveBy("n:<b>", dx, dy).
}
```

  Also check that the inspector's **Move** invokes `armMove` and the polite status reads `Click where to put <label>`; that after `NodesMoved` it reads `Moved <label>`; and that arrows with nothing inspected invoke nothing.
- [ ] Implement: `tabindex="0"` and `@onkeydown` on the diagram host div, with `@onkeydown:preventDefault` only for arrow keys while a node is inspected. Escape calls `disarm`.
- [ ] Commit `feat: move a node by keyboard or by Move and click` and push.

## Task 5 — Measure held stability and drag responsiveness

- [ ] In `test/graph-measure.test.mjs`:

```js
test('held nodes may not move by more than one unit', async () => {
  const { checkHeld } = await import('../deploy/workspace/graph-regression/measure.mjs');
  assert.equal(checkHeld({ a: { x: 0, y: 0 } }, { a: { x: 1, y: 0 } }).ok, true);
  assert.deepEqual(checkHeld({ a: { x: 0, y: 0 } }, { a: { x: 1.01, y: 0 } }).moved, ['a']);
  assert.deepEqual(checkHeld({ a: { x: 0, y: 0 } }, {}).moved, ['a']);
});
test('drag gaps pass at 200 ms and fail above', async () => {
  const { checkDragGap } = await import('../deploy/workspace/graph-regression/measure.mjs');
  assert.equal(checkDragGap(200).ok, true);
  assert.equal(checkDragGap(200.1).ok, false);
});
```

- [ ] In `run.mjs`, on the reference large fixture: drag three drawn nodes while expansion runs, wait for the stop, and record their positions. Then follow, go **Back**, change direction, change back and reload, recording `modelPositions()` after each stop. Feed each pair to `checkHeld`, and `__graphMetrics.longestDragGapMs` to `checkDragGap`.
- [ ] Run `npm test`. Commit `test: measure held stability and drag gaps` and push. This ends the increment: post the handoff and stop.
