---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 4. Measure response time, coverage and find-the-entity tasks

Deliver B15 and B16 and collect the measurements specified by Q1, Q2, Q5, Q6, Q9 and Q10. Start after increment 3. Use ADR 0048 and the same Playwright/Chromium harness as the existing explorer. The user phase will run the suite and publish acceptance evidence.

## Task 10 — Measure actual drawing

- [ ] Add a deterministic test to `test/graph-explorer-renderer.test.mjs`. Use a clock in milliseconds and an injected next-frame scheduler; exercise the same recorder that mount uses. Include the case where multiple inputs precede one frame.

```js
test('metrics include the earliest pending input and first completed page', async () => {
  const {createGraphMetrics} = await import(new URL('graph-diagram.mjs', web));
  const frames = [];
  let now = 125;
  const m = createGraphMetrics(() => now, callback => frames.push(callback));
  m.open(100);
  m.firstDraw({a: {x: 0, y: 0}, b: {x: 180, y: 0}});
  m.input(130);
  m.input(150);
  now = 172;
  frames.splice(0).forEach(fn => fn());
  now = 200;
  m.stop('Covered', 5);
  const view = m.snapshot();
  assert.equal(view.firstViewMs, 25);
  assert.equal(view.expansionStoppedMs, 100);
  assert.equal(view.longestInputGapMs, 42);
  assert.equal(view.loadedNodes, 5);
  assert.equal(view.stopReason, 'Covered');
  assert.deepEqual(view.firstPagePositions.b, {x: 180, y: 0});
});
```

- [ ] Run the renderer tests, expecting the missing export. In `RuntimeKnowledge.Web/wwwroot/` attach a lightweight navigation timestamp listener before the Blazor router (load it from index.html). Mark result activation including keyboard activation, using the activated graph URL; consume the mark once for the matching entry. For direct loads use the navigation start time. Do not measure from diagram import or first HTTP completion. Reuse the current exploration's mark across incremental draws, reset on a new exploration, and clear stale marks on disposal.
- [ ] Implement the recorder in graph-diagram.mjs. Mark first view on the draw of the entry and its first page; split large pages into bounded frames, then observe the last such frame. Take a defensive copy of model coordinates at that point. Mark stop only when the final accepted revision has drawn and in-flight pages have drained. Record wheel/drag input using the original event timestamp on the performance timeline so queued input delay is counted. Track earliest outstanding input until the next drawn frame. Preserve the maximum across pauses/resumes of an exploration.
- [ ] Expose frozen snapshots through a read-only getter `window.__graphMetrics`; drop references on disposal and prevent disposed generations from clearing the current metrics. Limit data to counts, times, stop reason, IDs and coordinates. Deliver scheduler stop transitions from GraphExplorer through GraphDiagram, including cap reached while frames remain. Add a normal-run timing sample to run.json whenever a graph entry is exercised; baseline builds without hooks use externally recorded entry/draw times. Repeat the renderer suite. Review, commit `feat: expose graph expansion metrics for acceptance` and push.

## Task 11 — Publish a reproducible large fixture

- [ ] Create `test/large-graph-fixture.test.mjs` with this repeatability test. Use two distinct temporary roots so a cached output cannot pass.

```js
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {mkdtemp, readFile, rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import test from 'node:test';

test('two independent checkouts produce identical landscape manifests and Turtle', async t => {
  async function generate() {
    const root = await mkdtemp(join(tmpdir(), 'graph-landscape-'));
    t.after(() => rm(root, {recursive: true, force: true}));
    const id = execFileSync(process.execPath, ['deploy/workspace/graph-regression/seed-large-graph-fixture.mjs',
      join(root, 'checkouts'), join(root, 'bundle'), '--seed', '17'], {encoding: 'utf8'}).trim();
    assert.match(id, /^[0-9a-f]{64}$/);
    const manifest = await readFile(join(root, 'bundle', 'manifests', id + '.json'), 'utf8');
    const turtle = JSON.parse(manifest).files.find(f => f.role === 'graphTurtle');
    assert.ok(turtle);
    return {id, manifest, turtle: await readFile(join(root, 'bundle', 'blobs', turtle.sha256), 'utf8')};
  }
  assert.deepEqual(await generate(), await generate());
});
```

- [ ] Add a topology check over the bundle's **projection blob**, keyed by the full published keys. Starting at fixture/synthetic-landscape, kind node, IRI https://example.test/landscape/graph#Start, assert at least 2,000 other nodes reachable outgoing, three hubs with 150 outgoing assertions apiece, and exactly 50 island nodes, none reachable. Also run BFS over just the first 100 outgoing paths per node: the reachable count must exceed 1,500 without manual Load more. Test a different seed changes the fixture bytes. Expect the missing generator when running `node --test test/large-graph-fixture.test.mjs`.
- [ ] Put the acceptance-only CLI under `deploy/workspace/graph-regression/seed-large-graph-fixture.mjs`, per ADR 0048. Accept `<checkouts> <bundle> [--seed N]` and emit the single manifest digest. Use the pinned Git environment from test/fixtures/deterministic-git.mjs. Follow the representative setup's source registration, committed graph manifest, evidence blob and division build, then call buildBundle/writeBundle from src/workspace/bundle.mjs. Normal seed-fixture.mjs keeps its current inputs and output. Build a four-child tree on 2,001 graph nodes, rooted at Start (parent index floor((i−1)/4)). Attach 150 separate leaves to each of three existing tree leaves, plus a disconnected 50-node chain. Use the seed to vary stable labels or sibling identities. Use graph assertions between nodes with shared committed evidence, so the projected edges appear in traversal. Ordinary ontology class declarations alone do not create these edges.
- [ ] Provide a separate fixture root with its own retained manifest, fixture-state and checkout metadata. Add a large mode to run-home-lab-graph-regression.ps1 and the acceptance fixture preparation path it invokes. Use the existing acceptance bundle upload/activation path with the newly built digest and verify the live active digest before measuring. Select a dedicated acceptance deployment or restore and verify the prior Order Fulfilment digest in cleanup when switching an existing acceptance workspace. Retain the standard harness's exact source, seven-Turtle and journal checks. In large mode verify the landscape source and its manifest/inputs independently, log in directly at its Start, and skip Order-specific preflight/traverse/cleanup. Never register this fixture in the division source inventory outside its temporary checkout. Run the focused test, then the existing bundle/fixture tests. Review, commit `test: add deterministic large graph fixture` and push.

## Task 12 — Run coverage and cap measurements

- [ ] Add pure report assertions to a Node test for `deploy/workspace/graph-regression/measure.mjs`. At a Covered stop supply a loaded Unexpanded inside the 3×3 rectangle and expect a failure. Move it just outside and expect zero uncovered, with each occupied cell counted once. On a shared cell boundary use half-open cells, including the outermost maximum in the last cell. Assert a CapReached stop with outstanding unexpanded nodes is valid. With 501 ms or an empty gesture sample fail Q2; with 500 ms pass. An omitted final first-page node must fail stability.
- [ ] Implement `--measure` as a reader-only large-fixture mode in run.mjs. Keep the existing deployment revision, authentication and input validation. Prepare the request listener, marks and frame observer before choosing the Start search result. Take **two** samples:
  1. Stop at Covered at a narrow initial extent. Compare positions for all first-page IDs in model coordinates, inspect the current node expansion states and extent through the diagram, assert zero unexpanded inside, and record occupied cells / 9. Ensure the chosen viewport really reaches Covered. An empty scene, AllReachable or CapReached cannot stand in for it.
  2. Zoom out and pan as needed until the cap. Interleave at least ten actual wheel/pan gestures with outstanding expansion reads and verify samples occurred during expansion. Capture the configured cap, concurrency, first and final stop times, maximum input-to-frame gap, final node count, heap used (Chromium CDP Runtime.getHeapUsage), stop reason and first-page stability. Snapshot auto requests in flight when the cap is crossed. Only those page completions may increase the count thereafter. Check that every distinct entity from those pages appears and that later settled gestures start zero requests. Never wait for a manual busy continuation to reach the cap.
- [ ] Write `expansion-report.json` alongside run.json in the per-run evidence directory. Include both sample stop reasons, snapshot, revision, fixture seed, cap and timing units. Record per-gesture gaps with their maximum. Use counts keyed by published identity for comparisons and omit record content. Run the focused report tests then the increment 1 runner with `--measure` and the **large** fixture root/digest (no E/B cases). A complete report has a Covered sample, a CapReached sample, measured memory and stable positions. Only the agreed 500 ms bound applies to response time. Record untuned numbers before changing frame size or spacing; re-run the same fixture if tuning. Review, commit `test: measure graph expansion on the large fixture` and push.

## Task 13 — Freeze the task set and measure both builds

- [ ] Create false-click-tasks.json under graph-regression before measuring. Use the standard fixture's graph nodes in Both direction. Store complete start/target keys, visible label and source, the expected distance and a deterministic sequence of labelled neighbour choices for the old explorer. Use these four distinct tasks; validate distances by BFS on the pinned projection before either run.

| Reader | Start | Target (label and owning source) | Shortest path |
| --- | --- | --- | --- |
| Business | Order processing, ecommerce component | Ecommerce, fixture/ecommerce system | 2 |
| Business | Order processing, ecommerce component | Warehouse fulfilment, fixture/ecommerce external | 3 |
| Technical | Fulfilment processing, warehouse component | Warehouse fulfilment, fixture/warehouse system | 2 |
| Technical | Fulfilment processing, warehouse component | Accounting, fixture/warehouse external | 3 |

  The component connects to its container, the container to its system, and the system to its external. Identify the external by source as well as label. Record the fixed task bytes' SHA-256 in both runs.
- [ ] Create false-clicks.mjs and add `--false-clicks` and `--baseline` to run.mjs. Unit-test the scoring with follows=4, backs=1, distance=3 (two excess), and zero follows/backs to a distance-three target (zero excess). Keep raw actions and distance alongside the non-negative excess count; negative numbers imply no false clicks. A failed target fails the task even with zero excess. Mismatched task digests or fixture snapshots invalidate the comparison.
- [ ] Run the new **harness** against the unchanged pre-feature **app** on the pinned Order Fulfilment fixture. Record the deployed 40-character revision of the last pre-feature build and verify it contains the door-to-door explorer. If main has advanced since branching, verify the revision the baseline actually serves. In baseline mode use only DOM, diagramFor and actions supported by that build. Follow the fixed choices while counting actual Follow and Back activations; verify each target's full key in the inspector. Commit those observations in false-click-baseline.json. No simulated baseline values.
- [ ] Use the identical tasks on the wide view. For each, choose its start via search, locate the visible target label and source in the drawn model, zoom so the label is readable, and activate it at its rendered canvas position. Verify the details identify the target without following an intermediate. Record per-task follows, backs, excess, reachedTarget and excess minus baseline excess. All targets must be reached. Leave differences and both times as reported measurements. Keep the evidence path, revision pair and digest for the user handoff.
- [ ] Run the scorer tests, baseline and wide runs using the increment 1 command with the matching mode flags and no case selectors. Review, commit `test: report false clicks against the door-to-door baseline` and push. Confirm CI and hand off the real evidence and baseline revision. Stop before increment 5.
