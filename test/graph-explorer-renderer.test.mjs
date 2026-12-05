import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const web = new URL('../runtime/RuntimeKnowledge.Web/wwwroot/', import.meta.url);
const vendor = new URL('vendor/cytoscape/3.35.0/', web);

test('the browser package preserves the pinned upstream module and license', async () => {
  for (const [file, hash] of [
    ['cytoscape.esm.min.mjs', 'aa33b0103bbdb721aeb1506000cb6e056692400baba7264c552d000b09da01f2'],
    ['LICENSE', 'eb319c6e6f233607f71e8e2f450391751883cfc0eeb3ca7ef574c13d1d9c2203']
  ]) {
    assert.equal(createHash('sha256').update(await readFile(new URL(file, vendor))).digest('hex'), hash);
  }
});

test('refreshing a workspace edge moves the existing arrow to the edited endpoints', async () => {
  const { reconcileEdges } = await import(new URL('graph-diagram.mjs', web));
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true, elements: [
    { data: { id: 'n:commerce' } }, { data: { id: 'n:warehouse' } }
  ] });
  try {
    const initial = { id: 'r:handoff', source: 'n:commerce', target: 'n:warehouse', label: 'Original', origin: 'runtime' };
    reconcileEdges(cy, [initial]);
    reconcileEdges(cy, [{ ...initial, source: initial.target, target: initial.source, label: 'Reversed' }]);
    assert.equal(cy.edges().length, 1);
    const edge = cy.getElementById(initial.id);
    assert.equal(edge.source().id(), 'n:warehouse');
    assert.equal(edge.target().id(), 'n:commerce');
    assert.equal(edge.data('label'), 'Reversed');
    assert.equal(edge.hasClass('workspace'), true);
  } finally {
    cy.destroy();
  }
});

test('places siblings deterministically without moving their parent', async () => {
  const { placeBeside, expansionArea, insideArea } = await import(new URL('graph-diagram.mjs', web));
  const root = { a: { x: 0, y: 0 } };
  const ids = Array.from({ length: 200 }, (_, i) => 'child-' + i);
  const edges = ids.map(target => ({ source: 'a', target }));
  const place = () => placeBeside(ids, edges, root, new Set(['0,0']));
  const { positions, occupancy } = place();
  assert.deepEqual(positions, place().positions);
  assert.equal(occupancy.size, 201);
  assert.deepEqual(positions.a, { x: 0, y: 0 });
  assert.equal(Object.keys(root).length, 1);
  const area = expansionArea({ x1: 0, y1: 0, w: 10, h: 20 });
  assert.deepEqual(area, { x1: -10, y1: -20, x2: 20, y2: 40 });
  assert.deepEqual(insideArea(area, { a: root.a, b: { x: 21, y: 0 } }, ['a', 'b']), ['a']);
});

test('placement keeps existing positions, anchors on a placed neighbour and honours the limit', async () => {
  const { placeBeside } = await import(new URL('graph-diagram.mjs', web));
  const first = placeBeside(['a', 'b'], [{ source: 'a', target: 'b' }], {}, new Set());
  assert.deepEqual(first.positions.a, { x: 0, y: 0 });
  const more = placeBeside(['a', 'b', 'c', 'd'], [{ source: 'b', target: 'c' }, { source: 'c', target: 'd' }],
    first.positions, first.occupancy, first.parents);
  assert.deepEqual(more.positions.a, first.positions.a);
  assert.deepEqual(more.positions.b, first.positions.b);
  assert.ok(Math.hypot(more.positions.c.x - first.positions.b.x, more.positions.c.y - first.positions.b.y) >= 179);
  assert.ok(Object.hasOwn(more.positions, 'd'));
  const limited = placeBeside(['x', 'y', 'z'], [{ source: 'a', target: 'x' }, { source: 'a', target: 'y' }, { source: 'a', target: 'z' }],
    first.positions, first.occupancy, first.parents, 2);
  assert.deepEqual(limited.placed, ['x', 'y']);
  const unanchored = placeBeside(['q'], [], first.positions, first.occupancy);
  assert.equal(Object.hasOwn(unanchored.positions, 'q'), false);
});

test('no two placed nodes share a grid cell over a two-level tree', async () => {
  const { placeBeside } = await import(new URL('graph-diagram.mjs', web));
  const ids = ['root'];
  const edges = [];
  for (let i = 0; i < 14; i++) {
    ids.push('c' + i);
    edges.push({ source: 'root', target: 'c' + i });
    for (let j = 0; j < 13; j++) {
      ids.push(`c${i}-${j}`);
      edges.push({ source: 'c' + i, target: `c${i}-${j}` });
    }
  }
  const { positions, occupancy } = placeBeside(ids, edges, {}, new Set());
  assert.equal(Object.keys(positions).length, ids.length);
  assert.equal(occupancy.size, ids.length);
});

test('diagram actions use stable identities and the badge only loads more', async () => {
  assert.equal(typeof globalThis.document, 'undefined');
  const { bindGraphActions, diagramFor } = await import(new URL('graph-diagram.mjs', web));
  assert.equal(diagramFor({}), null);
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true, layout: { name: 'preset' }, elements: [
    { data: { id: 'n:a' }, position: { x: 0, y: 0 } }, { data: { id: 'n:b' }, position: { x: 300, y: 0 }, classes: 'busy' },
    { data: { id: 'p:assertion', source: 'n:a', target: 'n:b' } },
    { data: { id: 'r:contribution', source: 'n:a', target: 'n:b' } }
  ] });
  const actions = [];
  try {
    bindGraphActions(cy, {
      follow: id => actions.push(['follow', id]),
      inspect: id => actions.push(['inspect', id]),
      loadMore: id => actions.push(['more', id])
    });
    cy.getElementById('n:b').emit({ type: 'tap', position: { x: 300, y: 0 } });
    for (const id of ['p:assertion', 'r:contribution']) cy.getElementById(id).emit({ type: 'tap', position: { x: 150, y: 0 } });
    cy.getElementById('n:b').emit({ type: 'tap', position: { x: 355, y: -20 } });
    cy.getElementById('n:b').emit({ type: 'dbltap', position: { x: 300, y: 0 } });
    cy.getElementById('p:assertion').emit({ type: 'dbltap', position: { x: 150, y: 0 } });
    assert.deepEqual(actions, [
      ['inspect', 'n:b'], ['inspect', 'p:assertion'], ['inspect', 'r:contribution'], ['more', 'n:b'], ['follow', 'n:b']
    ]);
  } finally {
    cy.destroy();
  }
});

test('edges without a twin are straight and parallel edges stay bezier and distinct', async () => {
  const { reconcileEdges } = await import(new URL('graph-diagram.mjs', web));
  const source = await readFile(new URL('graph-diagram.mjs', web), 'utf8');
  assert.match(source, /'curve-style': 'straight'/);
  assert.match(source, /edge\[\?parallel\][^\n]*'curve-style': 'bezier'/);
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true, elements: [{ data: { id: 'a' } }, { data: { id: 'b' } }] });
  try {
    reconcileEdges(cy, [
      { id: 'p:1', source: 'a', target: 'b', label: 'x', origin: 'published', parallel: true },
      { id: 'r:1', source: 'a', target: 'b', label: 'x', origin: 'runtime', parallel: true }
    ]);
    assert.equal(cy.edges().length, 2);
    assert.equal(cy.edges('[?parallel]').length, 2);
  } finally {
    cy.destroy();
  }
});

function modelOf(generation, revision, nodes, edges, extra = {}) {
  return {
    generation, revision, focus: nodes[0], selectedId: null,
    nodes: nodes.map(id => ({ id, label: id, expansion: 'Unexpanded', busy: false })),
    edges: edges.map(([source, target], i) => ({ id: `e:${source}>${target}:${i}`, source, target, label: 'x', origin: 'published', parallel: false })),
    ...extra
  };
}

async function headlessRenderer(options = {}) {
  const { createRenderer } = await import(new URL('graph-diagram.mjs', web));
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true });
  const frames = [];
  const reports = [];
  const { callbacks = {}, ...rendererOptions } = options;
  const renderer = createRenderer(cy, { candidates: (...report) => reports.push(report), ...callbacks }, {
    requestFrame: callback => { frames.push(callback); return frames.length; },
    cancelFrame: handle => { frames[handle - 1] = null; },
    extent: () => ({ x1: -10000, y1: -10000, w: 20000, h: 20000 }),
    ...rendererOptions
  });
  const flush = () => { while (frames.some(Boolean)) frames.splice(0).forEach(callback => callback?.()); };
  return { cy, renderer, frames, reports, flush };
}

test('re-rendering with more nodes adds at most 60 elements a frame and never moves existing nodes', async () => {
  const { cy, renderer, frames, reports, flush } = await headlessRenderer();
  try {
    const ids = ['a', ...Array.from({ length: 150 }, (_, i) => 'n' + i)];
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id])));
    assert.equal(cy.elements().length, 0);
    let previous = 0;
    const sizes = [];
    while (frames.some(Boolean)) {
      frames.splice(0).forEach(callback => callback?.());
      sizes.push(cy.elements().length - previous);
      previous = cy.elements().length;
    }
    assert.ok(sizes.every(size => size <= 60), sizes.join());
    assert.equal(cy.nodes().length, 151);
    assert.equal(cy.edges().length, 150);
    const before = Object.fromEntries(cy.nodes().map(node => [node.id(), { ...node.position() }]));
    const grown = [...ids, 'late'];
    renderer.render(modelOf(1, 2, grown, [...ids.slice(1).map(id => ['a', id]), ['n0', 'late']]));
    flush();
    for (const [id, spot] of Object.entries(before)) assert.deepEqual(cy.getElementById(id).position(), spot);
    assert.equal(cy.nodes().length, 152);
    assert.equal(reports.at(-1)[3], true);
    assert.equal(reports.at(-1)[1], 2);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('a render carries only new or changed elements and keeps everything already drawn', async () => {
  const { cy, renderer, reports, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']]));
    flush();
    const before = cy.getElementById('b').position();
    const update = modelOf(1, 2, ['b', 'd'], [['b', 'd']], { focus: 'b', selectedId: 'c' });
    update.nodes[0].expansion = 'Expanded';
    update.edges[0].id = 'e:b>d';
    renderer.render(update);
    flush();
    assert.deepEqual(cy.nodes().map(node => node.id()).sort(), ['a', 'b', 'c', 'd']);
    assert.equal(cy.edges().length, 3);
    assert.deepEqual(cy.getElementById('b').position(), before);
    assert.equal(cy.getElementById('b').data('expansion'), 'Expanded');
    assert.equal(cy.getElementById('a').hasClass('focus'), false, 'the old focus loses its marker');
    assert.equal(cy.getElementById('b').hasClass('focus'), true);
    assert.equal(cy.getElementById('c').hasClass('inspected'), true);
    assert.deepEqual(new Set(reports.at(-1)[2]), new Set(['a', 'c', 'd']), 'candidates still cover nodes sent earlier');

    renderer.render({ ...modelOf(1, 3, [], []), focus: 'b', selectedId: null,
      edges: [{ id: 'e:d>e', source: 'd', target: 'e', label: 'x', origin: 'published', parallel: false }] });
    flush();
    assert.equal(cy.getElementById('c').hasClass('inspected'), false);
    assert.equal(cy.getElementById('e:d>e').empty(), true, 'an edge waits for an endpoint that has not arrived');
    assert.equal(reports.at(-1)[3], true);
    renderer.render({ ...modelOf(1, 4, ['e'], []), focus: 'b' });
    flush();
    assert.equal(cy.getElementById('e:d>e').empty(), false, 'the waiting edge is drawn once its endpoint arrives');
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('a node waits for its anchor, a new generation resets, and dispose cancels pending frames', async () => {
  const { cy, renderer, frames, reports, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['b', 'c'], ['a', 'b']]));
    flush();
    assert.equal(cy.nodes().length, 3);
    const first = cy.getElementById('a').position();
    renderer.render(modelOf(2, 1, ['z', 'y'], [['z', 'y']]));
    flush();
    assert.equal(cy.nodes().length, 2);
    assert.deepEqual(cy.getElementById('z').position(), { x: 0, y: 0 });
    assert.deepEqual(first, { x: 0, y: 0 });
    const count = reports.length;
    renderer.render(modelOf(2, 2, ['z', 'y', 'x'], [['z', 'y'], ['y', 'x']]));
    renderer.dispose();
    flush();
    assert.equal(cy.nodes().length, 2);
    assert.equal(reports.length, count);
    assert.equal(frames.filter(Boolean).length, 0);
  } finally {
    cy.destroy();
  }
});

test('candidate reports list only drawn unexpanded nodes inside the area and are not repeated', async () => {
  const { cy, renderer, reports, flush } = await headlessRenderer({ extent: () => ({ x1: -200, y1: -200, w: 400, h: 400 }) });
  try {
    const ids = ['a', 'b', ...Array.from({ length: 40 }, (_, i) => 'n' + i)];
    const model = modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id]));
    model.nodes[0].expansion = 'Expanded';
    renderer.render(model);
    flush();
    const last = reports.at(-1);
    assert.equal(last[3], true);
    assert.ok(!last[2].includes('a'));
    assert.ok(last[2].length > 0 && last[2].length < 41);
    for (const id of last[2]) {
      const spot = cy.getElementById(id).position();
      assert.ok(spot.x >= -600 && spot.x <= 600 && spot.y >= -600 && spot.y <= 600);
    }
    const count = reports.length;
    renderer.render({ ...model });
    flush();
    assert.equal(reports.length, count);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('a viewport burst reports only its last extent and disposal cancels a report', async t => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { settle } = await import(new URL('graph-diagram.mjs', web));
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

test('panning reports newly exposed nodes once after the viewport settles', async () => {
  let area = { x1: -100, y1: -100, w: 200, h: 200 };
  const { cy, renderer, reports, flush } = await headlessRenderer({ extent: () => area, settleMs: 20 });
  try {
    const ids = ['a', ...Array.from({ length: 80 }, (_, i) => 'n' + i)];
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id])));
    flush();
    const before = reports.length;
    const initial = new Set(reports.at(-1)[2]);
    area = { x1: 1500, y1: -100, w: 200, h: 200 };
    cy.panBy({ x: -10, y: 0 });
    cy.panBy({ x: -10, y: 0 });
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id])));
    assert.equal(reports.length, before, 'no report while the viewport is moving');
    await new Promise(resolve => setTimeout(resolve, 80));
    assert.equal(reports.length, before + 1);
    assert.notDeepEqual(new Set(reports.at(-1)[2]), initial);
    renderer.dispose();
    cy.panBy({ x: 5, y: 0 });
    await new Promise(resolve => setTimeout(resolve, 80));
    assert.equal(reports.length, before + 1);
  } finally {
    cy.destroy();
  }
});

test('a taller diagram reports newly exposed nodes once after the resize settles', async () => {
  let area = { x1: -100, y1: -100, w: 200, h: 200 };
  const { cy, renderer, reports, flush } = await headlessRenderer({ extent: () => area, settleMs: 20 });
  try {
    const ids = ['a', ...Array.from({ length: 80 }, (_, i) => 'n' + i)];
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id])));
    flush();
    const before = reports.length;
    const initial = new Set(reports.at(-1)[2]);
    area = { x1: -100, y1: -100, w: 200, h: 2000 };
    cy.emit('resize');
    cy.emit('resize');
    assert.equal(reports.length, before, 'no report while the size is changing');
    await new Promise(resolve => setTimeout(resolve, 80));
    assert.equal(reports.length, before + 1);
    assert.notDeepEqual(new Set(reports.at(-1)[2]), initial);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('flying to a node pans without moving any node and completes after the node draws', async () => {
  const { cy, renderer, flush } = await headlessRenderer({ extent: () => ({ x1: -9000, y1: -9000, w: 18000, h: 18000 }) });
  try {
    const ids = ['a', 'b', 'c'];
    renderer.render(modelOf(1, 1, ids, [['a', 'b'], ['b', 'c']]));
    flush();
    const before = Object.fromEntries(cy.nodes().map(node => [node.id(), { ...node.position() }]));
    renderer.flyTo('c', 0);
    await new Promise(resolve => setTimeout(resolve, 50));
    for (const [id, spot] of Object.entries(before)) assert.deepEqual(cy.getElementById(id).position(), spot);
    renderer.render(modelOf(1, 2, [...ids, 'd'], [['a', 'b'], ['b', 'c'], ['c', 'd']]));
    renderer.flyTo('d', 0);
    flush();
    await new Promise(resolve => setTimeout(resolve, 50));
    assert.equal(cy.getElementById('d').empty(), false);
    for (const [id, spot] of Object.entries(before)) assert.deepEqual(cy.getElementById(id).position(), spot);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('restoring a viewport sets pan and zoom and offers no candidates', async () => {
  const { cy, renderer, reports, flush } = await headlessRenderer({ settleMs: 20 });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    const before = reports.length;
    renderer.restoreViewport({ pan: { x: 30, y: 50 }, zoom: 1.5 });
    await new Promise(resolve => setTimeout(resolve, 80));
    assert.deepEqual(cy.pan(), { x: 30, y: 50 });
    assert.equal(cy.zoom(), 1.5);
    assert.equal(reports.length, before);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('a restore after a new generation render is not followed by a fit', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    renderer.render(modelOf(2, 1, ['a', 'b'], [['a', 'b']]));
    renderer.restoreViewport({ pan: { x: 30, y: 50 }, zoom: 1.5 });
    flush();
    assert.deepEqual(cy.pan(), { x: 30, y: 50 });
    assert.equal(cy.zoom(), 1.5);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('metrics include the earliest pending input and first completed page', async () => {
  const { createGraphMetrics } = await import(new URL('graph-diagram.mjs', web));
  const frames = [];
  let now = 125;
  const m = createGraphMetrics(() => now, callback => frames.push(callback));
  m.open(100);
  m.firstDraw({ a: { x: 0, y: 0 }, b: { x: 180, y: 0 } });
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
  assert.deepEqual(view.firstPagePositions.b, { x: 180, y: 0 });
});

test('metrics keep the maximum gap across pauses, copy positions and ignore a second first draw', async () => {
  const { createGraphMetrics } = await import(new URL('graph-diagram.mjs', web));
  const frames = [];
  let now = 10;
  const m = createGraphMetrics(() => now, callback => frames.push(callback));
  m.open(0);
  const spots = { a: { x: 1, y: 2 } };
  m.firstDraw(spots);
  spots.a.x = 99;
  now = 20;
  m.firstDraw({ z: { x: 0, y: 0 } });
  m.input(12);
  now = 50;
  frames.splice(0).forEach(fn => fn());
  m.input(60);
  now = 70;
  frames.splice(0).forEach(fn => fn());
  const view = m.snapshot();
  assert.equal(view.firstViewMs, 10);
  assert.deepEqual(view.firstPagePositions, { a: { x: 1, y: 2 } });
  assert.equal(view.longestInputGapMs, 38);
  assert.ok(Object.isFrozen(view));
  assert.equal(view.expansionStoppedMs, null);
});

test('node and edge text uses the same minimum on-screen size', async () => {
  const { diagramStyles } = await import(new URL('graph-diagram.mjs', web));
  const sheet = diagramStyles('#222', '#fff');
  for (const selector of ['node', 'edge']) {
    const rule = sheet.find(row => row.selector === selector);
    assert.equal(rule.style['min-zoomed-font-size'], 8);
    assert.equal(rule.style.label, selector === 'node' ? 'data(display)' : 'data(label)');
  }
});

test('a node label is wrapped and cut to fit inside its box', async () => {
  const { fitLabel } = await import(new URL('graph-diagram.mjs', web));
  const measure = text => text.length * 8;
  const fits = text => text.split('\n').every(line => measure(line) <= 104);

  assert.equal(fitLabel('Order\nfixture/sales', '', measure), 'Order\nfixture/sales');
  const long = fitLabel('Customer order fulfilment workflow step\nfixture/sales-and-distribution', '', measure);
  assert.deepEqual(long.split('\n'), ['Customer', 'order fulfil…', 'fixture/sale…']);
  assert.ok(fits(long));
  const unbroken = fitLabel('CustomerOrderFulfilmentWorkflowStep\nx', '', measure);
  assert.deepEqual(unbroken.split('\n'), ['CustomerOrder', 'FulfilmentWo…', 'x']);
  assert.equal(fitLabel('Plain name without a source line here', '', measure), 'Plain name\nwithout a\nsource line…');
  const marked = fitLabel('Customer order fulfilment workflow\nx', ' (new)', measure);
  assert.ok(marked.split('\n')[1].endsWith('… (new)'));
  assert.ok(fits(marked));
});

test('the label threshold scales with the device pixel ratio', async () => {
  const { diagramStyles } = await import(new URL('graph-diagram.mjs', web));
  for (const selector of ['node', 'edge']) {
    assert.equal(diagramStyles('#222', '#fff', 2).find(row => row.selector === selector).style['min-zoomed-font-size'], 16);
  }
});

test('a tap inside a node selects the node even when an edge is nearer the pointer', async () => {
  // When zoomed far out Cytoscape's edge tolerance (8 screen pixels) covers whole nodes, so its
  // hit test can return an edge for a tap on a node (B11: nodes remain selectable).
  const { bindGraphActions } = await import(new URL('graph-diagram.mjs', web));
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true, layout: { name: 'preset' }, elements: [
    { data: { id: 'n:a' }, position: { x: 0, y: 0 } }, { data: { id: 'n:b' }, position: { x: 0, y: 180 } },
    { data: { id: 'n:c' }, position: { x: 0, y: 360 } },
    { data: { id: 'p:long', source: 'n:a', target: 'n:c' } }
  ] });
  const actions = [];
  try {
    bindGraphActions(cy, {
      follow: id => actions.push(['follow', id]),
      inspect: id => actions.push(['inspect', id]),
      loadMore: id => actions.push(['more', id])
    });
    cy.getElementById('p:long').emit({ type: 'tap', position: { x: 10, y: 190 } });
    cy.getElementById('p:long').emit({ type: 'dbltap', position: { x: 10, y: 190 } });
    cy.getElementById('p:long').emit({ type: 'tap', position: { x: 0, y: 90 } });
    cy.getElementById('p:long').emit({ type: 'dbltap', position: { x: 0, y: 90 } });
    assert.deepEqual(actions, [['inspect', 'n:b'], ['follow', 'n:b'], ['inspect', 'p:long']]);
  } finally {
    cy.destroy();
  }
});

test('a fly always ends with one report after the view settles, even when nothing new is in the area', async () => {
  const { cy, renderer, reports, flush } = await headlessRenderer({ settleMs: 20 });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['b', 'c']]));
    flush();
    const before = reports.length;
    renderer.flyTo('a', 0);
    renderer.flyTo('a', 0);
    assert.equal(reports.length, before, 'no report until the view settles');
    await new Promise(resolve => setTimeout(resolve, 80));
    assert.equal(reports.length, before + 1);
    assert.deepEqual(reports.at(-1), reports[before - 1]);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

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
    assert.deepEqual(cy.getElementById('b').position(), { x: 900, y: 40 });
  } finally { renderer.dispose(); cy.destroy(); }
});

test('holdNode frees the old cell only when no other node is in it, and takes the new one', async () => {
  const { holdNode, cellKey } = await import(new URL('graph-diagram.mjs', web));
  const state = { positions: {}, occupancy: new Set() };
  holdNode(state, 'b', 10, 10);
  holdNode(state, 'd', 20, 20);
  assert.equal(state.occupancy.size, 1);
  holdNode(state, 'b', 0, 300);
  assert.ok(state.occupancy.has(cellKey({ x: 10, y: 10 })));
  assert.ok(state.occupancy.has(cellKey({ x: 0, y: 300 })));
  assert.deepEqual(state.positions.b, { x: 0, y: 300 });
  holdNode(state, 'd', 500, 500);
  assert.equal(state.occupancy.has(cellKey({ x: 10, y: 10 })), false);
});

test('a held delta moves an already drawn node and nothing else, without reporting a move', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']]));
    flush();
    const before = { a: cy.getElementById('a').position(), c: cy.getElementById('c').position() };
    renderer.render(modelOf(1, 2, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']], { held: { b: { x: -700, y: 55 } } }));
    flush();
    assert.deepEqual(cy.getElementById('b').position(), { x: -700, y: 55 });
    assert.deepEqual(cy.getElementById('a').position(), before.a);
    assert.deepEqual(cy.getElementById('c').position(), before.c);
    assert.deepEqual(renderer.positions.b, { x: -700, y: 55 });
    assert.deepEqual(moves, []);
  } finally { renderer.dispose(); cy.destroy(); }
});

test('dragfree reports each node that moved as { id, x, y }', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    cy.getElementById('b').position({ x: 321, y: 123 });
    cy.getElementById('b').emit('dragfree');
    assert.deepEqual(moves, [[{ id: 'b', x: 321, y: 123 }]]);
    assert.deepEqual(renderer.positions.b, { x: 321, y: 123 });
    cy.getElementById('b').emit('dragfree');
    assert.equal(moves.length, 1);
    renderer.hold('a', 5, 6);
    assert.deepEqual(moves[1], [{ id: 'a', x: 5, y: 6 }]);
    assert.deepEqual(cy.getElementById('a').position(), { x: 5, y: 6 });
  } finally { renderer.dispose(); cy.destroy(); }
});

test('a group drag holds every selected node and keeps their offsets', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']]));
    flush();
    const [a, b, c] = ['a', 'b', 'c'].map(id => cy.getElementById(id));
    const before = { a: { ...a.position() }, b: { ...b.position() }, c: { ...c.position() } };
    b.select(); c.select();
    // Cytoscape moves the whole selection when one selected node is dragged.
    b.position({ x: before.b.x + 100, y: before.b.y + 50 });
    c.position({ x: before.c.x + 100, y: before.c.y + 50 });
    b.emit('dragfree');
    assert.equal(moves.length, 1);
    assert.deepEqual(moves[0].map(m => m.id).sort(), ['b', 'c']);
    const [mb, mc] = ['b', 'c'].map(id => moves[0].find(m => m.id === id));
    assert.deepEqual({ x: mc.x - mb.x, y: mc.y - mb.y }, { x: before.c.x - before.b.x, y: before.c.y - before.b.y });
    assert.deepEqual(renderer.positions.c, { x: mc.x, y: mc.y });
    assert.deepEqual(a.position(), before.a);
  } finally { renderer.dispose(); cy.destroy(); }
});

test('after a plain click selects another node only that node is selected and a drag reports only it', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']]));
    flush();
    const [a, b, c] = ['a', 'b', 'c'].map(id => cy.getElementById(id));
    a.select(); b.select();
    // Cytoscape's 'single' selection replaces the selection on a plain click: unselect the rest, select the target.
    cy.$(':selected').unmerge(c).unselect(); c.select();
    assert.deepEqual(cy.$(':selected').map(n => n.id()), ['c']);
    const before = { ...b.position() };
    c.position({ x: c.position().x + 40, y: c.position().y + 20 });
    c.emit('dragfree');
    assert.deepEqual(moves[0].map(m => m.id), ['c']);
    assert.deepEqual(b.position(), before);
  } finally { renderer.dispose(); cy.destroy(); }
});

test('the diagram selects with shift and a box, pans on a plain drag, and a background tap clears the selection', async () => {
  const { interactionOptions, bindGraphActions } = await import(new URL('graph-diagram.mjs', web));
  assert.equal(interactionOptions.boxSelectionEnabled, true);
  assert.equal(interactionOptions.selectionType, 'single');
  assert.equal(interactionOptions.autounselectify, false);
  assert.equal(interactionOptions.autoungrabify, false);
  assert.notEqual(interactionOptions.userPanningEnabled, false);
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true, elements: [{ data: { id: 'a' } }, { data: { id: 'b' } }] });
  try {
    bindGraphActions(cy, { inspect: () => {}, follow: () => {} });
    cy.nodes().select();
    assert.equal(cy.$(':selected').length, 2);
    cy.emit({ type: 'tap', position: { x: 0, y: 0 } });
    assert.equal(cy.$(':selected').length, 0);
    assert.equal(cy.userPanningEnabled(), true);
  } finally { cy.destroy(); }
});

test('metrics record the longest drag gap separately from input', async () => {
  const { createGraphMetrics } = await import(new URL('graph-diagram.mjs', web));
  const frames = [];
  let now = 0;
  const m = createGraphMetrics(() => now, callback => frames.push(callback));
  m.open(0);
  m.drag(100);
  now = 220;
  frames.splice(0).forEach(fn => fn());
  const view = m.snapshot();
  assert.equal(view.longestDragGapMs, 120);
  assert.equal(view.longestInputGapMs, 0);
});

test('a held position applies to a node that arrives in a later render of the generation', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    const { cellKey } = await import(new URL('graph-diagram.mjs', web));
    renderer.render(modelOf(1, 1, ['a'], [], { held: { b: { x: 900, y: 40 } } }));
    flush();
    renderer.render(modelOf(1, 2, ['a', 'b'], [['a', 'b']]));
    flush();
    assert.deepEqual(cy.getElementById('b').position(), { x: 900, y: 40 });
    renderer.render(modelOf(1, 3, ['a', 'b', 'c'], [['b', 'c']]));
    flush();
    assert.notEqual(cellKey(cy.getElementById('c').position()), cellKey({ x: 900, y: 40 }));
  } finally { renderer.dispose(); cy.destroy(); }
});

test('held nodes arriving together still add at most 60 elements a frame', async () => {
  const { cy, renderer, frames } = await headlessRenderer();
  try {
    const ids = ['a', ...Array.from({ length: 100 }, (_, i) => 'h' + i)];
    const held = Object.fromEntries(ids.map((id, i) => [id, { x: i * 200, y: 5000 }]));
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id]), { held }));
    const sizes = [];
    let previous = 0;
    while (frames.some(Boolean)) {
      frames.splice(0).forEach(callback => callback?.());
      sizes.push(cy.elements().length - previous);
      previous = cy.elements().length;
    }
    assert.ok(sizes.length > 1 && sizes.every(size => size <= 60), sizes.join());
    assert.equal(cy.nodes().length, 101);
    assert.deepEqual(cy.getElementById('h7').position(), { x: 1600, y: 5000 });
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('holding an id the renderer does not know does nothing', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    renderer.hold('ghost', 5, 6);
    assert.equal(moves.length, 0);
    assert.equal(Object.hasOwn(renderer.positions, 'ghost'), false);
    renderer.render(modelOf(1, 2, ['a', 'b', 'ghost'], [['a', 'b']]));
    flush();
    assert.equal(cy.getElementById('ghost').empty(), false);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('moveBy shifts a node and reports the new spot', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    const { x, y } = cy.getElementById('b').position();
    renderer.moveBy('b', 10, -50);
    assert.deepEqual(moves, [[{ id: 'b', x: x + 10, y: y - 50 }]]);
    assert.deepEqual(cy.getElementById('b').position(), { x: x + 10, y: y - 50 });
    renderer.moveBy('ghost', 10, 0);
    assert.equal(moves.length, 1);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('armMove then a background tap places the node exactly there, once', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    assert.equal(renderer.tapBackground({ x: 1, y: 1 }), false);
    renderer.armMove('b');
    assert.equal(renderer.tapBackground({ x: 333.5, y: -42 }), true);
    assert.deepEqual(cy.getElementById('b').position(), { x: 333.5, y: -42 });
    assert.deepEqual(moves, [[{ id: 'b', x: 333.5, y: -42 }]]);
    assert.equal(renderer.tapBackground({ x: 9, y: 9 }), false);
    assert.equal(moves.length, 1);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('disarm makes the next background tap do nothing', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    renderer.armMove('b');
    renderer.disarm();
    assert.equal(renderer.tapBackground({ x: 9, y: 9 }), false);
    assert.equal(moves.length, 0);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('a move or drag of the armed node disarms it so the next background tap does nothing', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']]));
    flush();
    renderer.armMove('b');
    renderer.moveBy('b', 10, 0);
    assert.equal(moves.length, 1);
    assert.equal(renderer.tapBackground({ x: 9, y: 9 }), false);
    assert.equal(moves.length, 1);
    renderer.armMove('b');
    cy.getElementById('b').position({ x: 77, y: 88 });
    cy.getElementById('b').emit('dragfree');
    assert.equal(moves.length, 2);
    assert.equal(renderer.tapBackground({ x: 9, y: 9 }), false);
    renderer.armMove('b');
    renderer.moveBy('c', 1, 1);
    assert.equal(renderer.tapBackground({ x: 5, y: 6 }), false);
  } finally {
    renderer.dispose();
    cy.destroy();
  }
});

test('a new exploration keeps the unheld focus at the origin and places unheld neighbours around it', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a'], []));
    flush();
    renderer.render(modelOf(2, 1, ['a', 'b', 'c', 'd'], [['a', 'b'], ['a', 'c'], ['a', 'd']], { held: { b: { x: 2000, y: 1500 } } }));
    flush();
    assert.deepEqual(cy.getElementById('a').position(), { x: 0, y: 0 });
    assert.deepEqual(cy.getElementById('b').position(), { x: 2000, y: 1500 });
    for (const id of ['c', 'd']) {
      const { x, y } = cy.getElementById(id).position();
      assert.ok(Math.hypot(x, y) <= 181, `${id} at ${x},${y} is not around the focus`);
    }
  } finally { renderer.dispose(); cy.destroy(); }
});

test('a node that is held before it is drawn is drawn at the held spot and the renderer goes idle', async () => {
  let idle = 0;
  const { cy, renderer, frames } = await headlessRenderer({ callbacks: { idle: () => idle++ } });
  try {
    const ids = ['a', ...Array.from({ length: 100 }, (_, i) => 'n' + i)];
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['a', id])));
    frames.splice(0).forEach(callback => callback?.());
    assert.equal(cy.getElementById('n90').empty(), true);
    renderer.hold('n90', 4321, -1234);
    let rounds = 0;
    while (frames.some(Boolean) && rounds++ < 20) frames.splice(0).forEach(callback => callback?.());
    assert.ok(rounds < 20, 'the renderer kept asking for frames');
    assert.deepEqual(cy.getElementById('n90').position(), { x: 4321, y: -1234 });
    assert.equal(renderer.pending, 0);
    assert.ok(idle > 0);
  } finally { renderer.dispose(); cy.destroy(); }
});

test('an echo of the current held spot does not snap a node that is being dragged', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    renderer.hold('b', 300, 40);
    cy.getElementById('b').position({ x: 350, y: 90 });   // mid-drag: no dragfree yet
    renderer.render(modelOf(1, 2, ['a', 'b'], [['a', 'b']], { held: { b: { x: 300, y: 40 } } }));
    flush();
    assert.deepEqual(cy.getElementById('b').position(), { x: 350, y: 90 });
  } finally { renderer.dispose(); cy.destroy(); }
});

test('a held delta does not move a node the reader is holding with the pointer', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    const node = cy.getElementById('b');
    node.position({ x: 350, y: 90 });
    node._private.grabbed = true;
    assert.equal(node.grabbed(), true);
    renderer.render(modelOf(1, 2, ['a', 'b'], [['a', 'b']], { held: { b: { x: -500, y: -500 } } }));
    flush();
    assert.deepEqual(node.position(), { x: 350, y: 90 });
  } finally { renderer.dispose(); cy.destroy(); }
});

test('a keyboard move of another node cancels Move, so a later background tap moves nothing', async () => {
  const moves = [];
  const { cy, renderer, flush } = await headlessRenderer({ callbacks: { moved: list => moves.push(list) } });
  try {
    renderer.render(modelOf(1, 1, ['a', 'x', 'y'], [['a', 'x'], ['a', 'y']]));
    flush();
    const before = cy.getElementById('x').position();
    renderer.armMove('x');
    renderer.moveBy('y', 10, 0);
    assert.equal(renderer.tapBackground({ x: 999, y: 999 }), false);
    assert.deepEqual(cy.getElementById('x').position(), before);
    assert.deepEqual(moves.map(list => list[0].id), ['y']);
  } finally { renderer.dispose(); cy.destroy(); }
});

test('arrow keys are claimed only without Alt, Ctrl or Meta, on the host, while a node is inspected', async () => {
  const { claimsArrowKey } = await import(new URL('graph-diagram.mjs', web));
  const host = { dataset: { graphInspecting: 'true' } };
  const key = (extra = {}) => ({ target: host, key: 'ArrowLeft', altKey: false, ctrlKey: false, metaKey: false, ...extra });
  assert.equal(claimsArrowKey(key(), host), true);
  assert.equal(claimsArrowKey(key({ shiftKey: true }), host), true);
  assert.equal(claimsArrowKey(key({ altKey: true }), host), false);
  assert.equal(claimsArrowKey(key({ ctrlKey: true }), host), false);
  assert.equal(claimsArrowKey(key({ metaKey: true }), host), false);
  assert.equal(claimsArrowKey(key({ key: 'a' }), host), false);
  assert.equal(claimsArrowKey(key({ target: {} }), host), false);
  assert.equal(claimsArrowKey(key(), { dataset: {} }), false);
});

async function sizedCy() {
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true });
  const size = { w: 800, h: 600 };
  cy.width = () => size.w; cy.height = () => size.h; cy.resize = () => cy;
  return { cy, size };
}

// Cytoscape reads its container's size once and keeps it until cy.resize(), which its own observers also call, on a
// 100 ms debounce. `area` is the container's real size; Cytoscape sees it only after a resize.
async function cachingCy() {
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const cy = cytoscape({ headless: true });
  const area = { w: 800, h: 600 };
  let seen = { ...area }, resized = 0;
  cy.width = () => seen.w; cy.height = () => seen.h;
  cy.resize = () => { seen = { ...area }; resized++; return cy; };
  return { cy, area, resized: () => resized };
}

const centreOf = (cy, area) => ({ x: (area.w / 2 - cy.pan().x) / cy.zoom(), y: (area.h / 2 - cy.pan().y) / cy.zoom() });

test('a spot on a cell edge is in one cell whichever side rounding leaves it, so no node is placed on another (#359)', async () => {
  const { cellKey, placeBeside } = await import(new URL('graph-diagram.mjs', web));
  // Straight above the origin, as automatic placement puts the focus's first neighbour.
  const n1 = { x: 180 * Math.cos(-Math.PI / 2), y: -180 };
  assert.equal(cellKey({ x: -2.842170943040401e-14, y: -180 }), cellKey(n1));
  // Beside an anchor whose parent is straight above it, the sixth spot tried is that same point less a rounding
  // error. The first five are taken, so only the cell's edge decides whether the new node lands on n1.
  const anchor = { x: 127.27922061357856, y: -52.72077938642144 };
  const positions = { p: { x: anchor.x, y: anchor.y - 180 }, a: anchor, n1 };
  const occupancy = new Set(Object.values(positions).map(cellKey));
  for (let step = 0; step < 5; step++) {
    const angle = Math.PI / 2 + Math.ceil(step / 2) * (step % 2 === 1 ? 1 : -1) * 2 * Math.PI / 8;
    occupancy.add(cellKey({ x: anchor.x + 180 * Math.cos(angle), y: anchor.y + 180 * Math.sin(angle) }));
  }
  const { positions: placed } = placeBeside(['b'], [{ source: 'a', target: 'b' }], positions, occupancy, { a: 'p' });
  assert.ok(Math.hypot(placed.b.x - n1.x, placed.b.y - n1.y) > 1, `b was placed on n1 at ${placed.b.x}, ${placed.b.y}`);
});

test('a resize keeps the same graph point at the centre and the zoom', async () => {
  const { followResize } = await import(new URL('graph-diagram.mjs', web));
  const { cy, area } = await cachingCy();
  try {
    cy.zoom(1.5); cy.pan({ x: 100, y: -40 });
    const follow = followResize(cy);
    const before = centreOf(cy, area);
    area.w = 1600; area.h = 1000;
    follow(false);
    assert.ok(Math.abs(centreOf(cy, area).x - before.x) <= 1 && Math.abs(centreOf(cy, area).y - before.y) <= 1);
    assert.equal(cy.zoom(), 1.5);
  } finally {
    cy.destroy();
  }
});

test('a resize keeps the centre when Cytoscape has already read the new size (#359)', async () => {
  const { followResize } = await import(new URL('graph-diagram.mjs', web));
  const { cy, area } = await cachingCy();
  try {
    cy.zoom(0.5); cy.pan({ x: 30, y: 12 });
    const follow = followResize(cy);
    for (const [w, h] of [[690, 470], [1280, 760], [375, 700]]) {
      const before = centreOf(cy, area);
      area.w = w; area.h = h;
      // Cytoscape's own debounced resize lands after the area changed but before the observer reports it.
      cy.resize();
      follow(false);
      const after = centreOf(cy, area);
      assert.ok(Math.hypot(after.x - before.x, after.y - before.y) * cy.zoom() <= 1,
        `${w}x${h}: centre moved from ${before.x}, ${before.y} to ${after.x}, ${after.y}`);
    }
  } finally {
    cy.destroy();
  }
});

test('restoring a view captured at another size puts the same point at the centre', async () => {
  const { captureView, restoreView } = await import(new URL('graph-diagram.mjs', web));
  const { cy, size } = await sizedCy();
  try {
    cy.zoom(0.8); cy.pan({ x: 55, y: 20 });
    const view = captureView(cy);
    size.w = 375; size.h = 812;
    cy.zoom(2); cy.pan({ x: 0, y: 0 });
    restoreView(cy, view);
    const after = captureView(cy);
    assert.ok(Math.abs(after.centreX - view.centreX) <= 1 && Math.abs(after.centreY - view.centreY) <= 1);
    assert.ok(Math.abs(after.zoom - view.zoom) <= view.zoom * 0.01);
  } finally {
    cy.destroy();
  }
});

test('restoring a view whose zoom is outside the allowed range clamps it first and still centres the point', async () => {
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const { captureView, restoreView } = await import(new URL('graph-diagram.mjs', web));
  for (const [zoom, expected] of [[10, 3], [0.01, 0.08]]) {
    const cy = cytoscape({ headless: true, minZoom: 0.08, maxZoom: 3 });
    cy.width = () => 800; cy.height = () => 600;
    try {
      restoreView(cy, { centreX: 120, centreY: -45, zoom });
      const after = captureView(cy);
      assert.equal(cy.zoom(), expected);
      assert.ok(Math.abs(after.centreX - 120) <= 1e-9 && Math.abs(after.centreY + 45) <= 1e-9,
        `zoom ${zoom}: centre ${after.centreX}, ${after.centreY}`);
    } finally {
      cy.destroy();
    }
  }
});

test('a resize observed after teardown leaves a destroyed Cytoscape alone', async () => {
  const { followResize } = await import(new URL('graph-diagram.mjs', web));
  const { cy, resized } = await cachingCy();
  const follow = followResize(cy);
  follow(false);
  assert.equal(resized(), 1);
  follow(true);
  assert.equal(resized(), 1);
  cy.destroy();
  assert.doesNotThrow(() => follow(false));
  assert.equal(resized(), 1);
});

test('a new generation with a saved view centres that point at its zoom instead of fitting', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    cy.width = () => 800; cy.height = () => 600;
    let fits = 0;
    const fit = cy.fit.bind(cy);
    cy.fit = (...args) => { fits++; return fit(...args); };
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']], { view: { centreX: 50, centreY: 60, zoom: 2 } }));
    flush();
    assert.equal(cy.zoom(), 2);
    assert.deepEqual(cy.pan(), { x: 400 - 50 * 2, y: 300 - 60 * 2 });
    assert.equal(fits, 0);
    renderer.render(modelOf(2, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    assert.equal(fits, 1, 'a later generation without a view fits as before');
  } finally { renderer.dispose(); cy.destroy(); }
});

test('1,500 held nodes of a saved arrangement are drawn at their spots within the frame budget', async () => {
  const { cy, renderer, frames } = await headlessRenderer();
  try {
    const ids = ['focus', ...Array.from({ length: 1499 }, (_, i) => 's' + i)];
    const held = Object.fromEntries(ids.map((id, i) => [id, { x: i * 10, y: 0 }]));
    renderer.render(modelOf(1, 1, ids, ids.slice(1).map(id => ['focus', id]), { held }));
    const sizes = [];
    let previous = 0;
    while (frames.some(Boolean)) {
      frames.splice(0).forEach(callback => callback?.());
      sizes.push(cy.elements().length - previous);
      previous = cy.elements().length;
    }
    assert.ok(sizes.every(size => size <= 60), sizes.join());
    assert.equal(cy.nodes().length, 1500);
    assert.equal(cy.edges().length, 1499);
    for (const [id, spot] of Object.entries(held)) assert.deepEqual(cy.getElementById(id).position(), spot);
    assert.equal(renderer.pending, 0);
  } finally { renderer.dispose(); cy.destroy(); }
});

test('holdNode keeps a count per cell, so a hold frees and takes cells without scanning every position', async () => {
  const { holdNode, cellKey } = await import(new URL('graph-diagram.mjs', web));
  const spots = {};
  // Reading or writing one position is allowed; listing them all is the scan a hold must not do.
  const positions = new Proxy(spots, { ownKeys: () => { throw new Error('holdNode scanned every position'); } });
  const state = { positions, occupancy: new Set(), counts: new Map() };
  const shared = cellKey({ x: 10, y: 10 });
  holdNode(state, 'b', 10, 10);
  holdNode(state, 'd', 20, 20);
  assert.equal(state.counts.get(shared), 2);
  holdNode(state, 'b', 0, 300);
  assert.equal(state.counts.get(shared), 1);
  assert.ok(state.occupancy.has(shared), 'd still sits in the shared cell');
  assert.equal(state.counts.get(cellKey({ x: 0, y: 300 })), 1);
  holdNode(state, 'd', 500, 500);
  assert.equal(state.occupancy.has(shared), false);
  assert.equal(state.counts.has(shared), false);
  holdNode(state, 'd', 510, 510);
  assert.equal(state.counts.get(cellKey({ x: 500, y: 500 })), 1, 'a move within a cell keeps one count');
  assert.deepEqual(spots.d, { x: 510, y: 510 });
});

test('moving a held node out of a cell an automatically placed node shares keeps that cell taken', async () => {
  const { cellKey } = await import(new URL('graph-diagram.mjs', web));
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b'], [['a', 'b']]));
    flush();
    const spot = cy.getElementById('b').position();
    renderer.render(modelOf(1, 2, ['a', 'b', 'c'], [['a', 'b'], ['b', 'c']], { held: { c: { x: spot.x + 1, y: spot.y + 1 } } }));
    flush();
    renderer.hold('c', 5000, 5000);
    renderer.render(modelOf(1, 3, ['a', 'b', 'c', 'd'], [['a', 'b'], ['b', 'c'], ['a', 'd']]));
    flush();
    assert.notEqual(cellKey(cy.getElementById('d').position()), cellKey(spot));
  } finally { renderer.dispose(); cy.destroy(); }
});

test('nodes new to an arrangement are marked with a class and an "(new)" label until a later list leaves them out', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']], { newToArrangement: ['c'] }));
    flush();
    const c = cy.getElementById('c');
    assert.equal(c.hasClass('new-to-arrangement'), true);
    assert.equal(c.data('label'), 'c (new)');
    assert.equal(cy.getElementById('b').hasClass('new-to-arrangement'), false);
    assert.equal(cy.getElementById('b').data('label'), 'b');

    // A model without the list leaves the marks as they are, even when it resends the node.
    renderer.render({ ...modelOf(1, 2, ['c'], []), focus: 'a' });
    flush();
    assert.equal(c.hasClass('new-to-arrangement'), true);
    assert.equal(c.data('label'), 'c (new)');

    renderer.render({ ...modelOf(1, 3, [], []), focus: 'a', newToArrangement: [] });
    flush();
    assert.equal(c.hasClass('new-to-arrangement'), false);
    assert.equal(c.data('label'), 'c');
  } finally { renderer.dispose(); cy.destroy(); }
});

test('dismissing the marks clears the "(new)" label of a node that was never sent again (#357)', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a', 'b', 'c'], [['a', 'b'], ['a', 'c']], { newToArrangement: ['b', 'c'] }));
    flush();
    assert.equal(cy.getElementById('c').data('label'), 'c (new)');

    renderer.render({ ...modelOf(1, 2, [], []), focus: 'a', newToArrangement: [] });
    flush();
    for (const id of ['b', 'c']) {
      assert.equal(cy.getElementById(id).hasClass('new-to-arrangement'), false);
      assert.equal(cy.getElementById(id).data('label'), id);
    }
  } finally { renderer.dispose(); cy.destroy(); }
});

test('the "(new)" mark ends the entity name on the first line, and applies to a node that arrives later', async () => {
  const { cy, renderer, flush } = await headlessRenderer();
  try {
    renderer.render(modelOf(1, 1, ['a'], [], { newToArrangement: ['d'] }));
    flush();
    const later = modelOf(1, 2, ['a', 'd'], [['a', 'd']]);
    later.nodes[1].label = 'Order\nfixture/sales';
    renderer.render(later);
    flush();
    const d = cy.getElementById('d');
    assert.equal(d.hasClass('new-to-arrangement'), true);
    assert.equal(d.data('label'), 'Order (new)\nfixture/sales');
    assert.equal(d.data('display'), 'Order (new)\nfixture/sales');
    // A new exploration starts without marks.
    renderer.render(modelOf(2, 1, ['a', 'd'], [['a', 'd']]));
    flush();
    assert.equal(cy.getElementById('d').hasClass('new-to-arrangement'), false);
    assert.equal(cy.getElementById('d').data('label'), 'd');
  } finally { renderer.dispose(); cy.destroy(); }
});

test('an entity new to an arrangement has a 3px dotted outline in the ink colour, not a colour of its own', async () => {
  const { diagramStyles } = await import(new URL('graph-diagram.mjs', web));
  const styles = diagramStyles('#111111', '#ffffff');
  const mark = styles.find(rule => rule.selector === 'node.new-to-arrangement');
  // An outline, outside the border, so the border keeps the cues it carries (failed, inspected).
  assert.deepEqual(mark?.style, { 'outline-style': 'dotted', 'outline-width': 3, 'outline-color': '#111111' });
});

test('an entity that failed and is new to an arrangement keeps both its dashed border and its dotted mark', async () => {
  const { default: cytoscape } = await import(new URL('cytoscape.esm.min.mjs', vendor));
  const { diagramStyles } = await import(new URL('graph-diagram.mjs', web));
  const cy = cytoscape({ headless: true, styleEnabled: true, style: diagramStyles('#111111', '#ffffff'), elements: [
    { group: 'nodes', data: { id: 'a', label: 'A' }, classes: 'failed new-to-arrangement inspected' },
    { group: 'nodes', data: { id: 'b', label: 'B' }, classes: 'failed' }
  ] });
  try {
    const a = cy.getElementById('a');
    assert.equal(a.style('border-style'), 'dashed');
    assert.equal(a.style('outline-style'), 'dotted');
    assert.equal(a.style('outline-width'), '3px');
    // The inspected border still wins its colour and width.
    assert.equal(a.style('border-width'), '4px');
    assert.equal(cy.getElementById('b').style('outline-width'), '0px');
  } finally { cy.destroy(); }
});
