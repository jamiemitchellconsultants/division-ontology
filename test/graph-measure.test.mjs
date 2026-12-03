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
