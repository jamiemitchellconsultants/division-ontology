import assert from 'node:assert/strict';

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
  await expect(() => held.length > 0, 'a second-hop request is sent with no click');
  assert.ok(held.every(body => body.maxDepth === 1 && body.includeUnavailable === false));

  stage('E1 release the second hop and wait for a stop message');
  release();
  await waitForStop(page);
  const hops = new Set(held.map(body => body.start.identifier));
  assert.ok(hops.size > 0);
  pass('E1', 'A node beyond the first page appears with no click, and the status reaches a stop message',
    held.length + ' one-hop requests sent automatically; ' + (await status(page).innerText()));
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
const settleStop = page => page.waitForFunction(pattern => new RegExp(pattern).test(document.querySelector('[data-graph-expansion]')?.textContent ?? ''),
  stopped.source);

export async function e14({ origin, snapshot, login, stage, pass }) {
  const page = await login('reader');
  page.setDefaultTimeout(45000);
  const log = await openTree(page, origin, snapshot);
  await treeHeading(page, '').waitFor();
  const before = await state(page);
  const view = await viewport(page);
  const requests = log.length;
  stage('E14 select a neighbour and a relationship without moving the view');
  await page.getByRole('button', { name: 'Inspect ' + treeName('/0'), exact: true }).click();
  await page.getByRole('region', { name: 'Graph details', exact: true }).waitFor();
  await page.waitForTimeout(1000);
  assert.deepEqual(await viewport(page), view);
  assert.deepEqual((await state(page)).nodes.map(node => node.id).sort(), before.nodes.map(node => node.id).sort());
  await treeHeading(page, '').waitFor();
  assert.equal(log.length, requests, 'Selecting must not read again');
  pass('E14', 'Selecting a node changes neither the view, the loaded graph, the focus nor the requests',
    before.nodes.length + ' nodes, same pan and zoom, ' + requests + ' requests');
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
    await page.waitForTimeout(600);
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
