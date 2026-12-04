import assert from 'node:assert/strict';
import test from 'node:test';
import { checkResponseTime, checkStability, checkStop, coverage } from '../deploy/workspace/graph-regression/measure.mjs';

const area = { x1: 0, y1: 0, x2: 300, y2: 300 };
const node = (id, x, y, expansion = 'Expanded') => ({ id, x, y, expansion });

test('a Covered stop fails with an unexpanded node inside the area and passes just outside', () => {
  const inside = coverage({ area, nodes: [node('a', 150, 150), node('b', 10, 10, 'Unexpanded')] });
  assert.deepEqual(inside.uncovered, ['b']);
  assert.equal(checkStop('Covered', inside).ok, false);
  const outside = coverage({ area, nodes: [node('a', 150, 150), node('b', 301, 10, 'Unexpanded')] });
  assert.deepEqual(outside.uncovered, []);
  assert.equal(checkStop('Covered', outside).ok, true);
});

test('each occupied cell counts once and the outermost maximum belongs to the last cell', () => {
  const report = coverage({ area, nodes: [node('a', 10, 10), node('b', 20, 20), node('c', 100, 10), node('d', 300, 300)] });
  assert.equal(report.occupied, 3);
  assert.equal(report.occupancy, 3 / 9);
  assert.equal(coverage({ area, nodes: [node('a', 100, 100)] }).occupied, 1);
  assert.equal(coverage({ area, nodes: [node('a', 100, 100), node('b', 99.9, 99.9)] }).occupied, 2);
});

test('a CapReached stop with outstanding unexpanded nodes is valid', () => {
  const report = coverage({ area, nodes: [node('a', 10, 10, 'Unexpanded')] });
  assert.equal(checkStop('CapReached', report).ok, true);
  assert.equal(checkStop('Failed', report).ok, false);
});

test('only the 500 ms bound applies to response time and an empty sample fails', () => {
  assert.equal(checkResponseTime([120, 500]).ok, true);
  assert.equal(checkResponseTime([120, 501]).ok, false);
  assert.equal(checkResponseTime([]).ok, false);
});

test('an omitted or moved first-page node fails stability', () => {
  const first = { a: { x: 0, y: 0 }, b: { x: 180, y: 0 } };
  assert.equal(checkStability(first, { a: { x: 0, y: 0 }, b: { x: 180, y: 0 }, c: { x: 1, y: 1 } }).ok, true);
  assert.deepEqual(checkStability(first, { a: { x: 0, y: 0 } }).missing, ['b']);
  assert.deepEqual(checkStability(first, { a: { x: 0, y: 0 }, b: { x: 181, y: 0 } }).moved, ['b']);
  assert.equal(checkStability({}, {}).ok, false);
});

test('held nodes may not move by more than one unit', async () => {
  const { checkHeld } = await import('../deploy/workspace/graph-regression/measure.mjs');
  assert.equal(checkHeld({ a: { x: 0, y: 0 } }, { a: { x: 1, y: 0 } }).ok, true);
  assert.equal(checkHeld({ a: { x: 0, y: 0 } }, { a: { x: 0.99, y: 0 } }).ok, true);
  assert.deepEqual(checkHeld({ a: { x: 0, y: 0 } }, { a: { x: 1.01, y: 0 } }).moved, ['a']);
  assert.equal(checkHeld({ a: { x: 0, y: 0 } }, { a: { x: 1.01, y: 0 } }).ok, false);
});

test('a held node that does not load again is reported as missing, not moved (B6)', async () => {
  const { checkHeld } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const missing = checkHeld({ a: { x: 0, y: 0 }, b: { x: 5, y: 5 } }, { a: { x: 0, y: 0 } });
  assert.equal(missing.ok, true);
  assert.deepEqual(missing.moved, []);
  assert.deepEqual(missing.missing, ['b']);
  const both = checkHeld({ a: { x: 0, y: 0 }, b: { x: 5, y: 5 } }, { a: { x: 9, y: 0 } });
  assert.equal(both.ok, false);
  assert.deepEqual(both.moved, ['a']);
  assert.deepEqual(both.missing, ['b']);
});

test('a held check with nothing held before fails', async () => {
  const { checkHeld } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const empty = checkHeld({}, { a: { x: 0, y: 0 } });
  assert.equal(empty.ok, false);
  assert.ok(empty.reasons.length > 0);
});

test('drag gaps pass at 200 ms and fail above', async () => {
  const { checkDragGap } = await import('../deploy/workspace/graph-regression/measure.mjs');
  assert.equal(checkDragGap(199.9).ok, true);
  assert.equal(checkDragGap(200).ok, true);
  assert.equal(checkDragGap(200.1).ok, false);
});

test('a drag gap of zero or undefined means no drag was observed and fails', async () => {
  const { checkDragGap } = await import('../deploy/workspace/graph-regression/measure.mjs');
  assert.equal(checkDragGap(0).ok, false);
  assert.equal(checkDragGap(undefined).ok, false);
});

test('a fit check passes within 1 px and 500 ms and fails outside them', async () => {
  const { checkFit } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const ok = { elapsedMs: 500, size: { w: 1280, h: 800 }, target: { w: 1281, h: 800 }, centreShift: 1 };
  assert.equal(checkFit(ok).ok, true);
  assert.equal(checkFit({ ...ok, elapsedMs: 501 }).ok, false);
  assert.equal(checkFit({ ...ok, size: { w: 1279, h: 800 }, target: { w: 1281, h: 800 } }).ok, false);
  assert.equal(checkFit({ ...ok, centreShift: 1.5 }).ok, false);
  assert.ok(checkFit({ ...ok, centreShift: 1.5 }).reasons.length > 0);
});

test('Q8 maximised layout: the frame covers the window and the diagram runs from the controls to the bottom padding', async () => {
  const { checkMaximisedLayout } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const good = { viewport: { width: 375, height: 812 }, frame: { top: 0, left: 0, right: 375, bottom: 812 }, framePaddingBottom: 8,
    controlsBottom: 300, diagramMarginTop: 8, diagram: { top: 308, bottom: 804 } };
  assert.deepEqual(checkMaximisedLayout(good), { ok: true, reasons: [] });
  assert.equal(checkMaximisedLayout({ ...good, diagram: { top: 308.9, bottom: 804.9 } }).ok, true);
  // The 6rem floor left the diagram running below the window.
  const below = checkMaximisedLayout({ ...good, diagram: { top: 308, bottom: 1100 } });
  assert.equal(below.ok, false);
  assert.match(below.reasons.join(), /bottom/);
  // A gap between the controls and the diagram leaves part of the window unused.
  const gap = checkMaximisedLayout({ ...good, diagram: { top: 320, bottom: 804 } });
  assert.equal(gap.ok, false);
  assert.match(gap.reasons.join(), /top/);
  const short = checkMaximisedLayout({ ...good, diagram: { top: 308, bottom: 700 } });
  assert.equal(short.ok, false);
  const uncovered = checkMaximisedLayout({ ...good, frame: { top: 0, left: 0, right: 375, bottom: 700 } });
  assert.equal(uncovered.ok, false);
  assert.match(uncovered.reasons.join(), /frame/);
});

test('Q1 first view passes at a 10% slower median and fails above it', async () => {
  const { checkFirstView } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const pass = checkFirstView([110, 110, 110, 110, 110], [100, 100, 100, 100, 100]);
  assert.equal(pass.ok, true);
  assert.equal(pass.arrangementMedianMs, 110);
  assert.equal(pass.automaticMedianMs, 100);
  assert.deepEqual(pass.reasons, []);
  const slow = checkFirstView([111, 111, 111, 111, 111], [100, 100, 100, 100, 100]);
  assert.equal(slow.ok, false);
  assert.match(slow.reasons.join(), /111/);
  // Only the medians count: one slow outlier on either side does not decide it.
  assert.equal(checkFirstView([90, 400, 110, 100, 105], [100, 100, 20, 100, 100]).ok, true);
  assert.equal(checkFirstView([111, 111, 111, 0, 0], [100, 100, 100, 999, 999]).ok, false);
  // The ratio is exact, so 1.1 times a median is not rounded below it.
  assert.equal(checkFirstView([33, 33, 33, 33, 33], [30, 30, 30, 30, 30]).ok, true);
  assert.equal(checkFirstView([3.3, 3.3, 3.3, 3.3, 3.3], [3, 3, 3, 3, 3]).ok, true);
});

test('Q1 first view needs five samples of each and fails with fewer', async () => {
  const { checkFirstView } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const four = checkFirstView([100, 100, 100, 100], [100, 100, 100, 100, 100]);
  assert.equal(four.ok, false);
  assert.match(four.reasons.join(), /five/);
  assert.equal(checkFirstView([100, 100, 100, 100, 100], [100, 100, 100, 100]).ok, false);
  assert.equal(checkFirstView([], []).ok, false);
  assert.equal(checkFirstView(undefined, undefined).ok, false);
  assert.equal(checkFirstView([100, 100, 100, null, 100], [100, 100, 100, 100, 100]).ok, false);
});

test('Q9 fidelity passes at exactly 1 unit and 1% zoom and fails just above either', async () => {
  const { checkFidelity } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const saved = { a: { x: 0, y: 0 }, b: { x: 10, y: 20 } };
  const view = { centreX: 50, centreY: 60, zoom: 2 };
  const exact = checkFidelity(saved, { a: { x: 1, y: 0 }, b: { x: 10.6, y: 20.8 } }, view, { centreX: 51, centreY: 60, zoom: 2.02 });
  assert.deepEqual(exact, { ok: true, moved: [], missing: [], centreShift: 1, zoomChange: exact.zoomChange, reasons: [] });
  assert.ok(Math.abs(exact.zoomChange - 0.01) < 1e-9);
  assert.equal(checkFidelity(saved, saved, view, { centreX: 50, centreY: 59, zoom: 1.98 }).ok, true);

  const moved = checkFidelity(saved, { a: { x: 1.01, y: 0 }, b: { x: 10, y: 20 } }, view, view);
  assert.equal(moved.ok, false);
  assert.deepEqual(moved.moved, ['a']);
  const centre = checkFidelity(saved, saved, view, { centreX: 51.01, centreY: 60, zoom: 2 });
  assert.equal(centre.ok, false);
  assert.match(centre.reasons.join(), /centre/);
  const zoomed = checkFidelity(saved, saved, view, { centreX: 50, centreY: 60, zoom: 2.021 });
  assert.equal(zoomed.ok, false);
  assert.match(zoomed.reasons.join(), /zoom/);
  assert.equal(checkFidelity(saved, saved, view, { centreX: 50, centreY: 60, zoom: 1.979 }).ok, false);
});

test('Q9 fidelity reports saved entities that are not drawn and fails when none is drawn', async () => {
  const { checkFidelity } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const view = { centreX: 0, centreY: 0, zoom: 1 };
  // After the first page only part of the arrangement is drawn, so absent entities are listed, not failed.
  const partial = checkFidelity({ a: { x: 0, y: 0 }, b: { x: 5, y: 5 } }, { a: { x: 0, y: 0 }, c: { x: 9, y: 9 } }, view, view);
  assert.equal(partial.ok, true);
  assert.deepEqual(partial.missing, ['b']);
  const none = checkFidelity({ a: { x: 0, y: 0 } }, {}, view, view);
  assert.equal(none.ok, false);
  assert.equal(checkFidelity({}, {}, view, view).ok, false);
  assert.equal(checkFidelity({ a: { x: 0, y: 0 } }, { a: { x: 0, y: 0 } }, view, null).ok, false);
});

test('the run status is pass only when no step failed or was skipped', async () => {
  const { runStatus } = await import('../deploy/workspace/graph-regression/measure.mjs');
  const step = status => ({ status, test: 't', expected: 'e', actual: 'a' });
  assert.equal(runStatus([step('PASS'), step('PASS')]), 'pass');
  assert.equal(runStatus([step('PASS'), step('SKIP')]), 'incomplete');
  assert.equal(runStatus([step('SKIP'), step('FAIL')]), 'fail');
  assert.equal(runStatus([]), 'pass');
});

test('only a passing run exits 0; an incomplete run has its own non-zero code', async () => {
  const { runExitCode } = await import('../deploy/workspace/graph-regression/measure.mjs');
  assert.equal(runExitCode('pass'), 0);
  assert.equal(runExitCode('fail'), 1);
  assert.equal(runExitCode('incomplete'), 2);
});
