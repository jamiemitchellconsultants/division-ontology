---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 2. Maximise

Deliver B25, B26 and B27, respecting Q5 and Q8. This is browser-only. The deployable result is a **Maximise** control that fills the window without reloading, follows window resizes, and restores the page as it was.

## Task 6 — Resize keeping the centre

- [ ] In `test/graph-explorer-renderer.test.mjs`, test `keepCentre` with a headless Cytoscape whose `width()` and `height()` are stubbed:

```js
test('a resize keeps the same graph point at the centre and the zoom', async () => {
  const { keepCentre } = await import(new URL('graph-diagram.mjs', web));
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true });
  let size = { w: 800, h: 600 };
  cy.width = () => size.w; cy.height = () => size.h; cy.resize = () => cy;
  cy.zoom(1.5); cy.pan({ x: 100, y: -40 });
  const centre = () => ({ x: (size.w / 2 - cy.pan().x) / cy.zoom(), y: (size.h / 2 - cy.pan().y) / cy.zoom() });
  const before = centre();
  keepCentre(cy, () => { size = { w: 1600, h: 1000 }; });
  assert.ok(Math.abs(centre().x - before.x) <= 1 && Math.abs(centre().y - before.y) <= 1);
  assert.equal(cy.zoom(), 1.5);
  cy.destroy();
});
```

  Add a `restoreView` test: capture at 800×600, change the size to 375×812, restore, and the centre and zoom match within 1 and 1%.
- [ ] Implement `keepCentre`, `captureView` and `restoreView`. In `mount`, add `new ResizeObserver(() => keepCentre(cy, () => {}))` on the host, guarded by `typeof ResizeObserver !== 'undefined'`, and disconnect it in `dispose`. The renderer's existing `viewport resize` handler already reports new candidates after the resize settles (B26).
- [ ] Commit `feat: keep the graph centre when its area resizes` and push.

## Task 7 — Maximise frame

- [ ] Add `runtime/RuntimeKnowledge.Tests/GraphExplorerMaximiseTests.cs`:

  | Setup and action | Observable result |
  | --- | --- |
  | Click **Maximise** | `.graph-explorer` has `data-graph-maximised="true"`, the button reads **Restore**, and a polite status reads "Graph maximised" |
  | Press Escape on `.graph-explorer` | The attribute is `false`, the status reads "Graph restored", and `focusMaximise` interop is invoked |
  | Open the inspector's note editor (`ResumeEditor`), press Escape inside it | Still maximised |
  | Dispose and render the page again | It starts with `false` |
  | Click **Maximise** | No traversal request, and the exploration generation is unchanged |

- [ ] In `test/graph-measure.test.mjs`, check `checkFit({ elapsedMs: 500, size: { w: 1280, h: 800 }, target: { w: 1281, h: 800 }, centreShift: 1 })` passes, and that 501 ms, a 2 px size difference or a 1.5 px shift each fail.
- [ ] Implement: wrap the page body in `<div class="graph-explorer" data-graph-maximised="@(maximised ? "true" : "false")" @onkeydown="OnKey">`. `OnKey` restores on Escape unless `frame?.InspectorOpen && frame.ResumeEditor is not null`, or a `<dialog open>` exists (checked by JS interop `graphExplorer.dialogOpen()` added to `graph-navigation-mark.js`). Save `window.scrollY` before maximising and restore it after. In CSS:

```css
.graph-explorer[data-graph-maximised=true] { position: fixed; inset: 0; z-index: 50; overflow: auto;
  background: Canvas; padding: 0.5rem 1rem; display: flex; flex-direction: column; }
.graph-explorer[data-graph-maximised=true] .graph-diagram { flex: 1 1 auto; min-height: 0; height: auto; }
```

  `workspace.css` has no page background token, so `Canvas` follows its `color-scheme: light dark`. Keep the dark-mode rule's `--graph-ink` and `--graph-paper` working inside the frame.
- [ ] In `run.mjs`, maximise at 1280×800, resize to 375×812, restore, sample `inspectState()` within 500 ms of each, and pass each sample to `checkFit`.
- [ ] Commit `feat: let the graph fill the window` and push. This ends the increment: post the handoff and stop.
