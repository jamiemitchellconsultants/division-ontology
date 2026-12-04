import assert from 'node:assert/strict';
import { join } from 'node:path';

const ecommerceNode = id => ({ sourceId: 'fixture/ecommerce', kind: 'node', identifier: 'https://example.test/ecommerce/graph#' + id });
const encode = key => Buffer.from(JSON.stringify(key)).toString('base64url');
const same = (a, b) => a?.sourceId === b.sourceId && a?.kind === b.kind && a?.identifier === b.identifier;
const status = page => page.locator('[data-graph-expansion]');
const stopped = /^(The visible area is loaded|Everything reachable|The graph has reached)/;

async function openProcess(page) {
  await page.getByRole('searchbox', { name: 'Semantic search' }).fill('What happens after a customer places an order?');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.getByRole('region', { name: 'Search results' })
    .locator('a[href="graph/' + encode(ecommerceNode('component')) + '"]').first().click();
  await page.getByRole('heading', { level: 1, name: 'Order processing · fixture/ecommerce', exact: true }).waitFor();
}

async function positions(page) {
  return page.evaluate(async () => {
    const host = document.querySelector('[data-graph-diagram]');
    const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
    return bridge.diagramFor(host).modelPositions();
  });
}

async function waitForStop(page) {
  await page.waitForFunction(pattern => new RegExp(pattern).test(document.querySelector('[data-graph-expansion]')?.textContent ?? ''),
    stopped.source);
}

export async function e1({ login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const processKey = ecommerceNode('component');
  let release;
  const gate = new Promise(resolve => { release = resolve; });
  const held = [];
  await page.route('**/api/traverse', async route => {
    const body = route.request().postDataJSON();
    if (same(body.start, processKey) && !body.cursor) return route.continue();
    held.push(body);
    await gate;
    return route.continue();
  });

  stage('E1 open Order processing and see the first page before any second hop completes');
  await openProcess(page);
  await page.locator('[data-graph-edge]').first().waitFor();
  assert.equal(await status(page).innerText(), 'Filling in the graph…');
  assert.equal(await status(page).getAttribute('role'), 'status');
  assert.equal(await status(page).getAttribute('aria-live'), 'polite');
  await expect(() => held.length > 0, 'a second-hop request is sent with no click');
  assert.ok(held.every(body => body.maxDepth === 1 && body.includeUnavailable === false));

  stage('E1 release the second hop and wait for a stop message');
  release();
  await waitForStop(page);
  const hops = new Set(held.map(body => body.start.identifier));
  assert.ok(hops.size > 0);
  pass('E1', 'A node beyond the first page appears with no click, and the status reaches a stop message',
    held.length + ' one-hop requests sent automatically; ' + (await status(page).innerText()));

  stage('Q1 measure an unthrottled search result opening');
  const timedPage = await login('reader');
  await openProcess(timedPage);
  await waitForStop(timedPage);
  await timedPage.waitForFunction(() => Number.isFinite(window.__graphMetrics?.expansionStoppedMs));
  const metrics = await timedPage.evaluate(() => window.__graphMetrics);
  assert.ok(Number.isFinite(metrics.firstViewMs) && metrics.firstViewMs > 0);
  assert.ok(metrics.expansionStoppedMs >= metrics.firstViewMs);
  pass('Q1 search result', 'record first view and expansion stop after choosing Order processing',
    `${Math.round(metrics.firstViewMs)} ms to first view, ${Math.round(metrics.expansionStoppedMs)} ms to stop, ${metrics.loadedNodes} nodes, ${metrics.stopReason}`);
}

export async function e12({ login, stage, pass }) {
  const page = await login('reader');
  const focus = ecommerceNode('component');
  const attempts = [];
  let failedRequest;
  await page.route('**/api/traverse', async route => {
    const body = route.request().postDataJSON();
    if (same(body.start, focus)) return route.continue();
    attempts.push(body);
    if (failedRequest) return route.continue();
    failedRequest = body;
    await route.fulfill({
      status: 503,
      json: { status: 503, code: 'unavailable', title: 'Temporary fixture failure' }
    });
  });

  stage('E12 keep the first page visible when automatic expansion fails');
  await openProcess(page);
  const retry = page.locator('[data-graph-expansion-retry]');
  await retry.waitFor();
  assert.equal(await status(page).innerText(), 'Some of the graph could not be loaded.');
  const before = await positions(page);
  assert.ok(Object.keys(before).length > 1);

  stage('E12 retry the failed hop and preserve the loaded positions');
  const requestsBeforeRetry = attempts.length;
  await retry.click();
  await expect(() => attempts.slice(requestsBeforeRetry).some(body => same(body.start, failedRequest.start)),
    'the failed expansion request is retried');
  await waitForStop(page);
  const after = await positions(page);
  for (const [id, spot] of Object.entries(before)) assert.deepEqual(after[id], spot);
  assert.equal(await retry.count(), 0);
  pass('E12', 'a transient automatic expansion failure offers Retry and preserves the loaded graph',
    'The failed hop was retried, a stop reason appeared, and every previously drawn node stayed in place.');
}

export async function e4({ login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  let release;
  const gate = new Promise(resolve => { release = resolve; });
  const processKey = ecommerceNode('component');
  await page.route('**/api/traverse', async route => {
    const body = route.request().postDataJSON();
    if (same(body.start, processKey) && !body.cursor) return route.continue();
    await gate;
    return route.continue();
  });
  stage('E4 record first-page positions, then compare them after expansion stops');
  await openProcess(page);
  await page.locator('[data-graph-edge]').first().waitFor();
  await page.waitForFunction(async () => {
    const host = document.querySelector('[data-graph-diagram]');
    const bridge = host && await import(new URL(host.dataset.graphModule, document.baseURI));
    return Object.keys(bridge?.diagramFor(host)?.modelPositions() ?? {}).length > 1;
  });
  const before = await positions(page);
  release();
  await waitForStop(page);
  const after = await positions(page);
  for (const [id, spot] of Object.entries(before)) assert.deepEqual(after[id], spot);
  pass('E4', 'Nodes placed from the first page keep their positions after expansion',
    Object.keys(before).length + ' first-page nodes unchanged among ' + Object.keys(after).length);
}

export async function e9({ origin, snapshot, login, stage, pass }) {
  const order = { sourceId: 'fixture/ecommerce', kind: 'concept', identifier: 'https://example.test/ecommerce/ontology#Order' };
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const cursors = [];
  await page.route('**/api/traverse', route => {
    const body = route.request().postDataJSON();
    if (same(body.start, order) && body.cursor) cursors.push(body.cursor);
    return route.continue();
  });
  stage('E9 open Order outgoing with more than 100 relationships');
  const [first] = await Promise.all([
    page.waitForResponse(r => new URL(r.url()).pathname === '/api/traverse' &&
      same(r.request().postDataJSON().start, order) && !r.request().postDataJSON().cursor),
    page.goto(origin + '/graph/' + encode(order) + '?direction=outgoing')
  ]);
  const firstPage = await first.json();
  assert.equal(firstPage.snapshotId, snapshot);
  assert.ok(firstPage.nextCursor, 'The seeded focus must have a second page');
  await waitForStop(page);
  assert.equal(cursors.length, 0, 'No automatic request may use the focus cursor');

  stage('E9 activate the badge and see exactly the cursor request, with focus and viewport unchanged');
  const view = () => page.evaluate(async () => {
    const host = document.querySelector('[data-graph-diagram]');
    const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
    return bridge.diagramFor(host).captureViewport();
  });
  const before = await view();
  const badge = await page.evaluate(async () => {
    const host = document.querySelector('[data-graph-diagram]');
    const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
    const diagram = bridge.diagramFor(host);
    const id = Object.keys(diagram.modelPositions())[0];
    const at = diagram.renderedPosition(id);
    const box = host.getBoundingClientRect();
    const zoom = diagram.captureViewport().zoom;
    return { x: box.left + at.x + (60 - 14) * zoom, y: box.top + at.y + (-25 + 11) * zoom };
  });
  await page.mouse.click(badge.x, badge.y);
  await expect(() => cursors.length === 1, 'the cursor request follows the badge click');
  assert.equal(cursors[0], firstPage.nextCursor);
  assert.deepEqual(await view(), before);
  await page.getByRole('heading', { level: 1, name: 'Order · fixture/ecommerce', exact: true }).waitFor();
  pass('E9', 'A node with more than 100 relationships loads its next page only on badge activation',
    'one cursor request, focus and viewport unchanged');
}

async function expect(condition, description) {
  const deadline = Date.now() + 30000;
  while (Date.now() < deadline) {
    if (condition()) return;
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new assert.AssertionError({ message: 'Timed out: ' + description });
}

const treeRoot = { sourceId: 'fixture/ecommerce', kind: 'node', identifier: 'urn:synthetic:tree' };
const treeKey = path => path === '' ? treeRoot : { ...treeRoot, identifier: 'urn:synthetic:tree' + path };

function treePage(start, snapshot) {
  const path = start.identifier.slice('urn:synthetic:tree'.length);
  const children = path.length >= 7 ? [] : [0, 1, 2].map(n => path + '/' + n);
  const entity = key => ({ key, label: key.identifier, available: true, annotationPage: { entries: [] },
    provenance: { key, sourceCommit: 'synthetic', snapshotId: snapshot, basis: null, evidence: [] } });
  return {
    snapshotId: snapshot, gaps: [], truncated: false,
    entities: [entity(start), ...children.map(child => entity(treeKey(child)))],
    paths: children.map(child => ({ steps: [{ key: { ...treeRoot, kind: 'assertion', identifier: 'urn:synthetic:edge' + child },
      runtimeId: null, from: start, to: treeKey(child), label: 'contains', direction: 'outgoing', origin: 'published',
      provenance: null }] }))
  };
}

async function openTree(page, origin, snapshot) {
  const log = [];
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.route('**/api/traverse', route => {
    const body = route.request().postDataJSON();
    log.push({ start: body.start.identifier, direction: body.direction, cursor: body.cursor ?? null, at: Date.now() });
    return route.fulfill({ status: 200, contentType: 'application/json', json: treePage(body.start, snapshot) });
  });
  await page.goto(origin + '/graph/' + encode(treeRoot) + '?direction=outgoing');
  await page.locator('[data-graph-diagram]').waitFor();
  await page.waitForFunction(() => /^The visible area is loaded/.test(document.querySelector('[data-graph-expansion]')?.textContent ?? ''));
  return log;
}

const state = page => page.evaluate(async () => {
  const host = document.querySelector('[data-graph-diagram]');
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  return bridge.diagramFor(host).inspectState();
});

const outside = ({ area, nodes }) => nodes
  .filter(node => node.expansion === 'Unexpanded' && (node.x < area.x1 || node.x > area.x2 || node.y < area.y1 || node.y > area.y2))
  .sort((a, b) => Math.hypot(a.x, a.y) - Math.hypot(b.x, b.y))[0];

const inside = ({ area }, node) => node.x >= area.x1 && node.x <= area.x2 && node.y >= area.y1 && node.y <= area.y2;
const requestedCount = (log, label) => log.filter(entry => entry.start === label.split('\n')[0]).length;

async function canvasCentre(page) {
  const box = await page.locator('[data-graph-diagram]').boundingBox();
  return { box, x: box.x + box.width / 2, y: box.y + box.height / 2 };
}

export async function e6({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  const target = outside(await state(page));
  assert.ok(target, 'The synthetic tree must leave an unexpanded node outside the area');
  const before = log.length;
  stage('E6 zoom out until the area admits ' + target.label.split('\n')[0]);
  const { x, y } = await canvasCentre(page);
  await page.mouse.move(x, y);
  for (let step = 0; step < 30 && !inside(await state(page), target); step++) await page.mouse.wheel(0, 200);
  await expect(() => requestedCount(log, target.label) === 1, 'one request for the exposed node after the viewport settles');
  assert.ok(log.length > before);
  pass('E6', 'Zooming out after a stop sends new traversal requests', (log.length - before) + ' new requests, ' + target.label + ' requested once');
}

export async function e7({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  const target = outside(await state(page));
  assert.ok(target, 'The synthetic tree must leave an unexpanded node outside the area');
  stage('E7 pan in small steps and pause');
  const { box } = await canvasCentre(page);
  const from = { x: box.x + box.width - 20, y: box.y + 20 };
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  for (let step = 0; step < 200; step++) {
    const now = await state(page);
    if (inside(now, target)) break;
    const dx = target.x > now.area.x2 ? 1 : target.x < now.area.x1 ? -1 : 0;
    const dy = target.y > now.area.y2 ? 1 : target.y < now.area.y1 ? -1 : 0;
    await page.mouse.move(from.x - dx * (step + 1) * 6, from.y - dy * (step + 1) * 6, { steps: 2 });
    assert.equal(requestedCount(log, target.label), 0, 'No request for newly exposed nodes while moving');
  }
  await page.mouse.up();
  await expect(() => requestedCount(log, target.label) === 1, 'exactly one request after the pan settles');
  await page.waitForTimeout(600);
  assert.equal(requestedCount(log, target.label), 1);
  pass('E7', 'Panning to the edge requests newly exposed nodes once, after the pause', target.label + ' requested once after settle');
}

export async function e8({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  const identities = () => log.map(entry => entry.start + '|' + entry.direction + '|' + entry.cursor).sort();
  const settled = await state(page);
  const requests = identities();
  const positions = Object.fromEntries(settled.nodes.map(node => [node.id, [node.x, node.y]]));
  stage('E8 zoom in, pan back, wait for the debounced report');
  const { x, y } = await canvasCentre(page);
  await page.mouse.move(x, y);
  for (let step = 0; step < 5; step++) await page.mouse.wheel(0, -200);
  await page.mouse.move(x + 100, y + 100);
  await page.mouse.down();
  await page.mouse.move(x - 50, y - 50, { steps: 5 });
  await page.mouse.up();
  await page.waitForTimeout(800);
  const after = await state(page);
  assert.deepEqual(identities(), requests);
  assert.deepEqual(Object.fromEntries(after.nodes.filter(node => positions[node.id]).map(node => [node.id, [node.x, node.y]])), positions);
  assert.deepEqual(after.nodes.map(node => node.id).filter(id => positions[id]).sort(), Object.keys(positions).sort());
  pass('E8', 'Zooming in and panning back over covered territory sends no requests and moves nothing',
    requests.length + ' requests and ' + Object.keys(positions).length + ' positions unchanged');
}

const treeName = path => 'urn:synthetic:tree' + path + ' · fixture/ecommerce';
const treeHeading = (page, path) => page.getByRole('heading', { level: 1, name: treeName(path), exact: true });
const followButton = (page, path) => page.getByRole('button', { name: 'Follow ' + treeName(path), exact: true });
const viewport = page => page.evaluate(async () => {
  const host = document.querySelector('[data-graph-diagram]');
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  const { pan, zoom } = bridge.diagramFor(host).captureViewport();
  return { x: Math.round(pan.x), y: Math.round(pan.y), zoom: Math.round(zoom * 1000) / 1000 };
});
const centre = page => page.evaluate(async () => {
  const host = document.querySelector('[data-graph-diagram]');
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  const { centreX, centreY, zoom } = bridge.diagramFor(host).captureView();
  return { x: centreX, y: centreY, zoom: Math.round(zoom * 1000) / 1000 };
});
const settleStop = page => page.waitForFunction(pattern => new RegExp(pattern).test(document.querySelector('[data-graph-expansion]')?.textContent ?? ''),
  stopped.source);

export async function e14({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  await treeHeading(page, '').waitFor();
  const before = await state(page);
  const viewBefore = await centre(page);
  const requests = log.length;
  stage('E14 select a neighbour and a relationship without moving the view');
  await page.getByRole('button', { name: 'Inspect ' + treeName('/0'), exact: true }).click();
  await page.getByRole('region', { name: 'Graph details', exact: true }).waitFor();
  await page.waitForTimeout(1000);
  // Since #305 the details open beside the diagram, which narrows it, so the pan offset moves while the graph point at the
  // centre and the zoom, which define the viewport (rearrange-and-save-graph-layout U32), stay.
  const centred = await centre(page);
  assert.ok(Math.abs(centred.x - viewBefore.x) <= 0.5 && Math.abs(centred.y - viewBefore.y) <= 0.5 && centred.zoom === viewBefore.zoom,
    'Selecting keeps the centre and zoom');
  assert.deepEqual((await state(page)).nodes.map(node => node.id).sort(), before.nodes.map(node => node.id).sort());
  await treeHeading(page, '').waitFor();
  assert.equal(log.length, requests, 'Selecting must not read again');
  pass('E14', 'Selecting a node changes neither the view, the loaded graph, the focus nor the requests',
    before.nodes.length + ' nodes, same centre and zoom, ' + requests + ' requests');
}

export async function e17({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  async function tabTo(locator) {
    for (let n = 0; n < 200; n++) {
      if (await locator.evaluate(el => el === document.activeElement)) return;
      await page.keyboard.press('Tab');
    }
    throw new Error('The target was not reached by Tab');
  }
  stage('E17 Tab to a neighbour, follow it with Enter, then go Back with Enter');
  await tabTo(followButton(page, '/1'));
  await page.keyboard.press('Enter');
  await treeHeading(page, '/1').waitFor();
  await settleStop(page);
  const requests = log.length;
  await tabTo(page.getByRole('button', { name: 'Back', exact: true }));
  await page.keyboard.press('Enter');
  await treeHeading(page, '').waitFor();
  await page.waitForTimeout(1000);
  assert.equal(log.length, requests, 'Back by keyboard must not read again');
  pass('E17', 'The whole follow and Back route works from the keyboard', 'Follow with Enter opened /1, Back with Enter returned to the root');
}

// Waits until no traversal request has been sent for longer than a fly and its settle delay.
async function quiet(log, ms = 1000) {
  const deadline = Date.now() + 30000;
  while (Date.now() < deadline) {
    const last = log.at(-1)?.at ?? 0;
    if (Date.now() - last >= ms) return;
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new assert.AssertionError({ message: 'Timed out: traversal requests did not go quiet' });
}

export async function e19({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  const direction = page.getByLabel('Direction', { exact: true });
  const start = await viewport(page);
  stage('E19 follow three hops, each flying to the node');
  for (const path of ['/0', '/0/0', '/0/0/0']) {
    await followButton(page, path).click();
    await treeHeading(page, path).waitFor();
    await settleStop(page);
    await quiet(log);
  }
  assert.notDeepEqual(await viewport(page), start, 'The view should have flown to the followed node');
  const requests = log.length;

  stage('E19 Back three times restores each view with no request');
  const back = page.getByRole('button', { name: 'Back', exact: true });
  for (const path of ['/0/0', '/0', '']) {
    await back.click();
    await treeHeading(page, path).waitFor();
  }
  await page.waitForTimeout(1000);
  assert.equal(log.length, requests, 'Back inside the loaded graph must not read again');
  assert.deepEqual(await viewport(page), start);
  assert.equal(await page.getByText('The view was reloaded.', { exact: true }).count(), 0);

  stage('E19 change direction, then Back reloads the old direction');
  await followButton(page, '/0').click();
  await treeHeading(page, '/0').waitFor();
  const marker = log.length;
  await direction.selectOption('incoming');
  await expect(() => log.slice(marker).some(entry => entry.direction === 'incoming'), 'a traversal in the new direction');
  await back.click();
  await expect(() => log.slice(marker).some(entry => entry.direction === 'outgoing'), 'a fresh traversal in the old direction');
  await page.getByText('The view was reloaded.', { exact: true }).waitFor();
  assert.equal(await direction.inputValue(), 'outgoing');
  pass('E19', 'Following flies to the node, Back restores each view without requests, and a direction change makes Back reload',
    'three hops and three Backs with no request; the direction change reloaded with the notice');
}

const minReadableFontSize = 8;

// Reads the drawn diagram: the zoom, the target's label data, its on-screen font sizes, whether
// Cytoscape's rule draws labels (font size × 2^ceil(log2(zoom × pixel ratio)) against the threshold
// scaled by the pixel ratio), and how many pixels inside the target's box differ from its fill colour
// (its drawn text) across the diagram's canvas layers.
const drawn = (page, id) => page.evaluate(async ({ id, min }) => {
  const host = document.querySelector('[data-graph-diagram]');
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  const diagram = bridge.diagramFor(host);
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  const { zoom } = diagram.captureViewport();
  const node = diagram.inspectState().nodes.find(candidate => candidate.id === id);
  const at = diagram.renderedPosition(id);
  const half = { x: 60 * zoom * 0.7, y: 25 * zoom * 0.6 };
  let textPixels = 0;
  for (const canvas of host.querySelectorAll('canvas')) {
    if (!canvas.clientWidth) continue;
    const scale = canvas.width / canvas.clientWidth;
    const x = Math.max(0, Math.round((at.x - half.x) * scale));
    const y = Math.max(0, Math.round((at.y - half.y) * scale));
    const width = Math.min(canvas.width - x, Math.round(2 * half.x * scale));
    const height = Math.min(canvas.height - y, Math.round(2 * half.y * scale));
    if (width < 1 || height < 1) continue;
    const data = canvas.getContext('2d').getImageData(x, y, width, height).data;
    const counts = new Map();
    for (let i = 0; i < data.length; i += 4) {
      if (data[i + 3] < 250) continue;
      const colour = (data[i] << 16) | (data[i + 1] << 8) | data[i + 2];
      counts.set(colour, (counts.get(colour) ?? 0) + 1);
    }
    if (!counts.size) continue;
    const fill = [...counts.entries()].sort((a, b) => b[1] - a[1])[0][0];
    const [fr, fg, fb] = [fill >> 16, (fill >> 8) & 255, fill & 255];
    let differing = 0;
    for (let i = 0; i < data.length; i += 4) {
      if (data[i + 3] < 250) continue;
      if (Math.abs(data[i] - fr) + Math.abs(data[i + 1] - fg) + Math.abs(data[i + 2] - fb) > 96) differing++;
    }
    textPixels = Math.max(textPixels, differing);
  }
  const ratio = window.devicePixelRatio || 1;
  const scale = 2 ** Math.ceil(Math.log2(zoom * ratio));
  return { zoom, ratio, label: node?.label ?? null, nodeFont: 11 * zoom, edgeFont: 10 * zoom,
    readable: 11 * scale >= min * ratio, edgeReadable: 10 * scale >= min * ratio, textPixels, at };
}, { id, min: minReadableFontSize });

export async function e11({ evidenceDirectory, login, stage, pass, deviceScaleFactor = 1 }) {
  const page = await login('reader', deviceScaleFactor);
  assert.equal(await page.evaluate(() => window.devicePixelRatio), deviceScaleFactor);
  page.setDefaultTimeout(45000);
  await page.setViewportSize({ width: 1200, height: 800 });
  const button = name => page.getByRole('button', { name, exact: true });
  const details = page.getByRole('region', { name: 'Graph details', exact: true });
  const diagramHost = page.locator('[data-graph-diagram]');
  stage('E11 open Order processing and wait for expansion to stop');
  await openProcess(page);
  await page.locator('[data-graph-edge]').first().waitFor();
  await waitForStop(page);
  const inspectButton = page.locator('[data-graph-inspect-node]').first();
  const id = await inspectButton.getAttribute('data-graph-inspect-node');
  const name = (await inspectButton.getAttribute('aria-label')).replace(/^Inspect /, '');
  const centreOn = async zoom => page.evaluate(async ({ id, zoom }) => {
    const host = document.querySelector('[data-graph-diagram]');
    const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
    const diagram = bridge.diagramFor(host);
    const spot = diagram.modelPositions()[id];
    diagram.restoreViewport({ zoom, pan: { x: host.clientWidth / 2 - spot.x * zoom, y: host.clientHeight / 2 - spot.y * zoom } });
  }, { id, zoom });
  const zoomOut = async () => {
    const before = (await drawn(page, id)).zoom;
    await button('Zoom out').click();
    await page.waitForTimeout(150);
    return { before, after: (await drawn(page, id)).zoom };
  };

  stage('E11 draw ' + name + ' at a readable zoom');
  await centreOn(1);
  const readable = await drawn(page, id);
  assert.ok(readable.readable && readable.edgeReadable);
  assert.ok(readable.textPixels > 20, 'The label must be drawn at a readable zoom; saw ' + readable.textPixels + ' text pixels');
  await diagramHost.screenshot({ path: join(evidenceDirectory, 'e11-readable.png') });

  stage('E11 zoom out with the native control until labels fall below the threshold');
  let hidden = readable;
  for (let step = 0; step < 10 && hidden.readable; step++) {
    await zoomOut();
    hidden = await drawn(page, id);
  }
  assert.ok(!hidden.readable && !hidden.edgeReadable, 'Node and edge text must fall below the threshold');
  assert.ok(hidden.nodeFont < minReadableFontSize && hidden.edgeFont < minReadableFontSize);
  assert.ok(hidden.textPixels <= 2, 'No label may be drawn below the threshold; saw ' + hidden.textPixels + ' text pixels');
  assert.equal(hidden.label, readable.label, 'The label data stays on the node');
  await diagramHost.screenshot({ path: join(evidenceDirectory, 'e11-just-below.png') });

  stage('E11 zoom out to the minimum with the native control');
  for (let step = 0; step < 40; step++) {
    const { before, after } = await zoomOut();
    if (after >= before - 1e-9) break;
  }
  const minimum = await drawn(page, id);
  assert.ok(minimum.zoom <= 0.081, 'Zoom out must reach the minimum; stopped at ' + minimum.zoom);
  assert.ok(!minimum.readable && !minimum.edgeReadable && minimum.textPixels <= 2);
  assert.equal(minimum.label, readable.label);
  await diagramHost.screenshot({ path: join(evidenceDirectory, 'e11-minimum.png') });

  stage('E11 click ' + name + ' at its drawn position at the minimum zoom');
  // Zooming out exposes more of the graph; let expansion stop so the status line and list stop
  // changing the page layout before the click is aimed.
  await page.waitForTimeout(600);
  await waitForStop(page);
  const box = await diagramHost.boundingBox();
  const where = await page.evaluate(async id => {
    const host = document.querySelector('[data-graph-diagram]');
    const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
    const position = bridge.diagramFor(host).renderedPosition(id);
    return { x: position.x + host.clientLeft, y: position.y + host.clientTop };
  }, id);
  assert.ok(where.x > 0 && where.y > 0 && where.x < box.width && where.y < box.height, 'The node must be on screen');
  await page.mouse.click(box.x + where.x, box.y + where.y);
  await details.getByRole('heading', { level: 3, name, exact: true }).waitFor();
  assert.equal(await inspectButton.getAttribute('aria-pressed'), 'true');

  stage('E11 the neighbour list still names the connections and inspects one by keyboard');
  await button('Close details').click();
  const neighbours = page.getByRole('region', { name: 'Graph neighbours', exact: true });
  const rows = await neighbours.locator('[data-graph-edge]').count();
  assert.ok(rows > 0);
  const other = neighbours.locator('[data-graph-inspect-node]').nth(rows > 1 ? 1 : 0);
  const otherName = (await other.getAttribute('aria-label')).replace(/^Inspect /, '');
  await other.focus();
  await page.keyboard.press('Enter');
  await details.getByRole('heading', { level: 3, name: otherName, exact: true }).waitFor();

  stage('E11 zoom back in until labels are drawn again');
  await centreOn((await drawn(page, id)).zoom);
  let again = await drawn(page, id);
  for (let step = 0; step < 40 && (!again.readable || !again.edgeReadable); step++) {
    await button('Zoom in').click();
    await page.waitForTimeout(150);
    again = await drawn(page, id);
  }
  assert.ok(again.readable && again.edgeReadable);
  assert.ok(again.textPixels > 20, 'The label must reappear; saw ' + again.textPixels + ' text pixels');
  assert.equal(again.label, readable.label);
  assert.ok(again.label.endsWith('\n' + name.split(' · ').at(-1)), 'The label keeps its source line');
  await diagramHost.screenshot({ path: join(evidenceDirectory, 'e11-zoomed-back.png') });
  pass('E11 at ' + deviceScaleFactor + '× display scale', 'Labels too small to read are hidden and return on zoom-in; nodes stay selectable and the list stays usable',
    `pixel ratio ${readable.ratio}; text pixels ${readable.textPixels} at zoom ${readable.zoom.toFixed(2)}, ${hidden.textPixels} at ${hidden.zoom.toFixed(2)}, ` +
    `${again.textPixels} back at ${again.zoom.toFixed(2)}; clicked ${name} at zoom ${minimum.zoom.toFixed(2)}; ${rows} neighbour rows`);
}
