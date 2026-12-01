---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 5. Hide unreadable labels

Deliver B11 after increment 4. Keep the reader's selected item, its details and the native list accessible at every zoom. Use Q2's existing large-fixture measurement to check input response after the style change.

## Task 14 — Apply the zoom threshold and exercise both sides

- [ ] In `test/graph-explorer-renderer.test.mjs` exercise the stylesheet used by mount. Expose the existing style construction as `diagramStyles(ink, paper)` so the test and renderer share one definition. Add this test to the existing file.

```js
test('node and edge text uses the same minimum on-screen size', async () => {
  const {diagramStyles} = await import(new URL('graph-diagram.mjs', web));
  const sheet = diagramStyles('#222', '#fff');
  for (const selector of ['node', 'edge']) {
    const rule = sheet.find(row => row.selector === selector);
    assert.equal(rule.style['min-zoomed-font-size'], 8);
    assert.equal(rule.style.label, 'data(label)');
  }
});
```

- [ ] Run `node --test test/graph-explorer-renderer.test.mjs`. Expect a missing function or threshold. In `runtime/RuntimeKnowledge.Web/wwwroot/graph-diagram.mjs` add the numeric threshold to node/edge base rules. Leave the data label on each element so Cytoscape restores text automatically when the user zooms in. Preserve busy-node actions and keyboard labels. Return styles from diagramStyles and pass them through mount.
- [ ] Add E11 to expansion.mjs, run.mjs and the home-lab case selector. Sign in as reader and open Order processing. Capture a visible node at a zoom where its label is readable. Zoom to the minimum using the existing native control. Wait for the actual draw. Assert the effective font size × zoom is below the threshold, the label's data is still present, and clicking the rendered position opens details for the same key. Check the native list still names the focus's connections and supports inspecting one by keyboard. Zoom back in until text is above the threshold and verify the rendered label and source reappear. Save before/after canvas screenshots with the run's evidence so the user phase can inspect actual drawing.
- [ ] Run E11 locally using increment 1's reader command. Repeat Task 12 against the same landscape seed, cap, Chromium version and viewport. Record the before/after maximum input gap and check Q2's 500 ms bound. Re-run a suspected regression under matching conditions before attributing it to the stylesheet. The standard cases for geometry, navigation and paging must still pass.
- [ ] Review the staged changes, commit `feat: hide graph labels too small to read` and push. Verify the five increment handoffs, each task commit, focused and full test results, and green CI. Tick the build criteria and open the build PR that closes #282 using the required Narrative sections and current fingerprint. Post the final developer handoff to #277 with the reference fixture, timing report, task digest, baseline revision and per-task counts. Stop for review before the user phase.
