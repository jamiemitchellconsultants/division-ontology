import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { saveJson } from './fixture.mjs';

// Acceptance for #305, rearrange and save graph layout: browser walkthroughs of behaviours B1-B30 and the checks of
// Q5-Q7 on the standard Order Fulfilment fixture. Q1, Q3, Q4, Q8 and Q9 are measured on the large fixture by --measure.
// Each case saves only arrangements named with its run id and deletes them before it ends.

const graphNode = (source, part) => ({ sourceId: 'fixture/' + source, kind: 'node', identifier: 'https://example.test/' + source + '/graph#' + part });
export const keys = {
  warehouse: graphNode('warehouse', 'system'), warehouseService: graphNode('warehouse', 'container'),
  warehouseComponent: graphNode('warehouse', 'component'), warehouseAccounting: graphNode('warehouse', 'external'),
  ecommerce: graphNode('ecommerce', 'system'), ecommerceExternal: graphNode('ecommerce', 'external'),
  storefront: graphNode('ecommerce', 'container'), processing: graphNode('ecommerce', 'component'),
  accounting: graphNode('accounting', 'system'), accountingService: graphNode('accounting', 'container'),
  ledgers: graphNode('accounting', 'component'), bank: graphNode('accounting', 'external')
};
// Every focus a case saves an arrangement for. Preflight needs them free of the fixture accounts' arrangements.
export const caseFocuses = [keys.warehouse, keys.ecommerce, keys.accounting, keys.warehouseService, keys.processing, keys.storefront];

const encode = key => Buffer.from(JSON.stringify({ sourceId: key.sourceId, kind: key.kind, identifier: key.identifier })).toString('base64url');
export const nodeId = key => 'n:' + encode(key);
const sameKey = (a, b) => a.sourceId === b.sourceId && a.kind === b.kind && a.identifier === b.identifier;
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
const stopped = /^(The visible area is loaded|Everything reachable|The graph has reached)/;
const unitTolerance = 1;

async function until(description, condition, timeoutMs = 45000, seen) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const value = await condition();
    if (value) return value;
    if (Date.now() > deadline) {
      const last = seen ? await seen().catch(() => null) : null;
      throw new assert.AssertionError({ message: 'Timed out: ' + description + (last === null ? '' : ' (saw “' + last + '”)') });
    }
    await pause(100);
  }
}

const withDiagram = (page, action, ...args) => page.evaluate(async ({ action, args }) => {
  const host = document.querySelector('[data-graph-diagram]');
  if (!host) return null;
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  return bridge.diagramFor(host)?.[action](...args) ?? null;
}, { action, args });
const nodePositions = async page => Object.fromEntries(Object.entries((await withDiagram(page, 'modelPositions')) ?? {})
  .filter(([id]) => id.startsWith('n:')));
const view = page => withDiagram(page, 'captureView');
const near = (a, b, tolerance = unitTolerance) => Math.abs(a.x - b.x) <= tolerance && Math.abs(a.y - b.y) <= tolerance;
const text = async locator => ((await locator.count()) ? (await locator.first().innerText()).trim() : '');

// The latest bearer token the explorer sent, so API checks act as the same signed-in user with a fresh token.
function bearer(page) {
  let latest = null;
  page.on('request', request => {
    if (!new URL(request.url()).pathname.startsWith('/api/')) return;
    const value = request.headers().authorization;
    if (value?.startsWith('Bearer ')) latest = value;
  });
  return () => latest;
}

async function call(page, authorization, method, path, body) {
  return page.evaluate(async ({ authorization, method, path, body }) => {
    const headers = { 'content-type': 'application/json' };
    if (authorization) headers.authorization = authorization;
    const response = await fetch(path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), redirect: 'error' });
    const json = await response.json().catch(() => null);
    return { status: response.status, json };
  }, { authorization, method, path, body });
}

export function arrangementHelpers({ origin, run, stage }) {
  const made = new Map();
  const name = label => 'acceptance-' + run + '-' + label;

  async function openEntity(page, key, direction = 'both') {
    await page.goto(origin + '/graph/' + encode(key) + '?direction=' + direction);
    await settle(page);
  }
  async function openLink(page, id) {
    await page.goto(origin + '/graph/arrangement/' + id);
    await settle(page);
  }
  async function settle(page) {
    await page.locator('h1').first().waitFor();
    await until('a stop message', async () => stopped.test(await text(page.locator('[data-graph-expansion]'))));
    await until('the arrangement to finish opening', async () =>
      (await page.locator('[data-arrangement-unfinished]').count()) === 0 &&
      !/^Loading/.test(await text(page.locator('main [role=status] > p').filter({ hasText: /^Loading/ }))));
    let before = JSON.stringify(await nodePositions(page));
    await until('the drawn graph to go quiet', async () => {
      await pause(300);
      const now = JSON.stringify(await nodePositions(page));
      const quiet = now === before;
      before = now;
      return quiet;
    });
  }
  const picker = page => page.locator('[data-view-picker]');
  const pickerLabel = page => text(picker(page).locator('summary'));
  async function openPicker(page) {
    if (await picker(page).getAttribute('open') === null) await picker(page).locator('summary').click();
    await picker(page).getByRole('list', { name: 'Views' }).waitFor();
    return picker(page).getByRole('list', { name: 'Views' }).getByRole('button');
  }
  async function pickerEntries(page) {
    const entries = await openPicker(page);
    const rows = await entries.evaluateAll(buttons => buttons.map(button => ({
      name: button.querySelector('[data-view-name]')?.textContent ?? button.textContent.trim(),
      text: button.textContent.replace(/\s+/g, ' ').trim(), current: button.getAttribute('aria-current') === 'true',
      isNew: !!button.querySelector('[data-view-new]')
    })));
    await page.keyboard.press('Escape');
    return rows;
  }
  async function choose(page, viewName) {
    const entries = await openPicker(page);
    if (viewName === null) await entries.filter({ hasText: /^Automatic placement$/ }).click();
    else await entries.filter({ has: page.locator('[data-view-name]', { hasText: new RegExp('^' + viewName + '$') }) }).click();
  }
  const status = page => text(page.locator('[data-arrangement-status]'));
  const controls = page => page.locator('[data-arrangement-controls]');
  const button = (page, attribute) => controls(page).locator('[' + attribute + ']');
  const response = (page, method, pattern) => page.waitForResponse(reply => reply.request().method() === method &&
    pattern.test(new URL(reply.url()).pathname));

  // Save as (personal) or Save as shared through the name dialog. Returns the new arrangement's id and version.
  async function saveAs(page, label, { shared = false, owner } = {}) {
    await button(page, shared ? 'data-arrangement-save-as-shared' : 'data-arrangement-save-as').click();
    const dialog = page.locator('[data-arrangement-name-dialog]');
    await dialog.getByLabel('Name', { exact: true }).fill(label);
    const [reply] = await Promise.all([response(page, 'POST', /^\/api\/arrangements$/),
      dialog.getByRole('button', { name: 'Save arrangement', exact: true }).click()]);
    assert.equal(reply.status(), 201, 'Save as status');
    const saved = await reply.json();
    made.set(saved.id, { id: saved.id, owner, shared });
    await until('the save to be reported', async () => (await status(page)) === 'Saved “' + label + '”.');
    await settle(page);
    return saved;
  }
  async function save(page, label) {
    const [reply] = await Promise.all([response(page, 'PUT', /^\/api\/arrangements\/[0-9a-f-]+$/), button(page, 'data-arrangement-save').click()]);
    await until('the save to be reported', async () => (await status(page)) === 'Saved “' + label + '”.' || reply.status() !== 200);
    return reply;
  }
  async function record(page, authorization, id) {
    const reply = await call(page, authorization, 'GET', '/api/arrangements/' + id);
    assert.equal(reply.status, 200, 'Arrangement read status');
    return reply.json;
  }
  // Saves an arrangement through the API, for the cases that need one a reader could not make from the screen.
  async function seed(page, authorization, { label, focus, direction = 'both', positions, view, scope = 'personal', owner }) {
    const reply = await call(page, authorization, 'POST', '/api/arrangements', {
      name: label, scope, focus, direction, viewport: view, positions
    });
    assert.equal(reply.status, 201, 'Arrangement seed status');
    made.set(reply.json.id, { id: reply.json.id, owner, shared: scope === 'shared' });
    return reply.json;
  }
  // Every arrangement this case saved is deleted, by its owner or, for a shared one, by the manager.
  async function cleanup(sessions) {
    const failures = [];
    for (const item of [...made.values()].reverse()) {
      const session = sessions[item.shared ? 'manager' : item.owner];
      try {
        const current = await call(session.page, session.token(), 'GET', '/api/arrangements/' + item.id);
        if (current.status === 404) continue;
        assert.equal(current.status, 200);
        const reply = await call(session.page, session.token(), 'POST', '/api/arrangements/' + item.id + '/delete',
          { expectedVersion: current.json.version });
        assert.equal(reply.status, 204);
      } catch {
        failures.push(item.id);
      }
    }
    made.clear();
    if (failures.length) throw new Error('Temporary arrangements remain: ' + failures.join(', '));
  }
  // Drags a node by the given screen offset from its drawn centre. The node must be drawn inside the diagram.
  async function drag(page, id, dx, dy, { shift = false } = {}) {
    const box = await page.locator('[data-graph-diagram]').boundingBox();
    const spot = await withDiagram(page, 'renderedPosition', id);
    assert.ok(spot && spot.x > 20 && spot.y > 20 && spot.x < box.width - 20 && spot.y < box.height - 20, 'The node to drag is in view');
    if (shift) await page.keyboard.down('Shift');
    await page.mouse.move(box.x + spot.x, box.y + spot.y);
    await page.mouse.down();
    await page.mouse.move(box.x + spot.x + dx, box.y + spot.y + dy, { steps: 8 });
    await page.mouse.up();
    if (shift) await page.keyboard.up('Shift');
    await pause(200);
  }
  async function click(page, id, { shift = false } = {}) {
    const box = await page.locator('[data-graph-diagram]').boundingBox();
    const spot = await withDiagram(page, 'renderedPosition', id);
    assert.ok(spot, 'The node to click is drawn');
    if (shift) await page.keyboard.down('Shift');
    await page.mouse.click(box.x + spot.x, box.y + spot.y);
    if (shift) await page.keyboard.up('Shift');
    await pause(200);
  }
  // Nodes drawn at least `margin` px inside the diagram, focus last.
  async function inView(page, margin = 60) {
    const box = await page.locator('[data-graph-diagram]').boundingBox();
    const state = await withDiagram(page, 'inspectState');
    const ids = [];
    for (const node of state.nodes) {
      const spot = await withDiagram(page, 'renderedPosition', node.id);
      if (spot && spot.x > margin && spot.y > margin && spot.x < box.width - margin && spot.y < box.height - margin) ids.push(node.id);
    }
    return ids;
  }
  // A point of the diagram, in px from its corner, at least `gap` px from every drawn node.
  async function emptySpot(page, gap = 50) {
    const box = await page.locator('[data-graph-diagram]').boundingBox();
    const spots = [];
    for (const node of (await withDiagram(page, 'inspectState')).nodes) spots.push(await withDiagram(page, 'renderedPosition', node.id));
    for (let y = 40; y < box.height - 40; y += 20) {
      for (let x = 40; x < box.width - 40; x += 20) {
        if (spots.every(spot => !spot || Math.hypot(spot.x - x, spot.y - y) > gap)) return { x, y, box };
      }
    }
    throw new assert.AssertionError({ message: 'No empty canvas spot' });
  }
  return { name, made, openEntity, openLink, settle, picker, pickerLabel, pickerEntries, openPicker, choose, status, controls,
    button, response, saveAs, save, record, seed, cleanup, drag, click, inView, emptySpot, stage };
}

// Signs in each role once for a case and keeps its token current.
async function sessions(login, roles) {
  const result = {};
  for (const role of roles) {
    const page = await login(role);
    page.setDefaultTimeout(45000);
    result[role] = { page, token: bearer(page) };
  }
  return result;
}

// A session's bearer token; a page that has not called the API yet opens a graph once to get one.
async function tokenOf(session, origin) {
  if (session.page.isClosed()) return null;
  if (!session.token()) await session.page.goto(origin + '/graph/' + encode(keys.warehouse) + '?direction=both');
  return until('a bearer token', async () => session.token(), 30000);
}

async function withArrangements(context, roles, body) {
  const helpers = arrangementHelpers(context);
  const signedIn = await sessions(context.login, roles);
  let failure;
  try {
    await body(helpers, signedIn);
  } catch (error) {
    failure = error;
  }
  try {
    if (!signedIn.manager && [...helpers.made.values()].some(item => item.shared)) signedIn.manager = (await sessions(context.login, ['manager'])).manager;
    // A page the case closed signs in again, so its arrangements can still be removed.
    for (const [role, session] of Object.entries(signedIn)) {
      if (session.page.isClosed()) signedIn[role] = (await sessions(context.login, [role]))[role];
      await tokenOf(signedIn[role], context.origin);
    }
    await helpers.cleanup(signedIn);
  } catch (error) {
    if (!failure) failure = error;
  }
  if (failure) throw failure;
}

// Preflight: the fixture accounts have no arrangements for the foci the cases use, so the entity route (B13) and the
// picker counts (B28) start from automatic placement.
export async function preflight({ page, token }) {
  const reply = await call(page, token, 'GET', '/api/arrangements?limit=100');
  assert.equal(reply.status, 200, 'Arrangement list status');
  const busy = reply.json.items.filter(item => caseFocuses.some(focus => sameKey(focus, item.focus)) && (item.mine || item.scope === 'shared'));
  assert.equal(busy.length, 0, 'Arrangements already saved for the acceptance foci: ' + busy.map(item => item.name).join(', '));
}

// B1, B2, B5 and B6: drag a node; it stays where dropped through expansion, follow, Back, a direction change and a saved
// contribution. A click without movement selects.
export async function l1({ login, stage, pass, run, origin, track }) {
  await withArrangements({ login, stage, run, origin }, ['reader', 'manager'], async (h, { reader, manager }) => {
    const page = reader.page;
    stage('L1 B1 a click without movement selects and holds nothing');
    await h.openEntity(page, keys.warehouse);
    const shown = (await h.inView(page)).filter(id => id !== nodeId(keys.warehouse));
    assert.ok(shown.length >= 2, 'Two nodes besides the focus are in view');
    const [target, other] = shown;
    const before = await nodePositions(page);
    const viewBefore = await view(page);
    await h.click(page, target);
    await page.getByRole('region', { name: 'Graph details' }).getByRole('heading', { level: 3 }).waitFor();
    assert.deepEqual(await nodePositions(page), before, 'A click moves nothing');
    assert.equal(await page.locator('[data-graph-reset-layout]').count(), 0, 'A click holds nothing');

    stage('L1 B1 drag a node and drop it');
    await h.drag(page, target, 90, 60);
    const afterDrag = await nodePositions(page);
    const zoom = viewBefore.zoom;
    assert.ok(near(afterDrag[target], { x: before[target].x + 90 / zoom, y: before[target].y + 60 / zoom }, 2), 'The node is where it was dropped');
    for (const id of Object.keys(before).filter(id => id !== target)) assert.deepEqual(afterDrag[id], before[id], 'Only the dragged node moved');
    await page.locator('[data-graph-reset-layout]').waitFor();
    const viewAfter = await view(page);
    assert.ok(Math.abs(viewAfter.zoom - viewBefore.zoom) < 1e-9 && near({ x: viewAfter.centreX, y: viewAfter.centreY }, { x: viewBefore.centreX, y: viewBefore.centreY }, 1e-6), 'Dragging keeps the viewport');
    assert.match(await text(page.locator('h1')), /^Warehouse fulfilment · fixture\/warehouse$/, 'Dragging keeps the focus');
    const edgesFollow = await page.evaluate(() => document.querySelectorAll('[data-graph-edge]').length);
    pass('L1.1 B1', 'a click selects without moving; a dragged node stays where dropped, held, with focus and viewport unchanged',
      'moved by ' + Math.round(afterDrag[target].x - before[target].x) + ', ' + Math.round(afterDrag[target].y - before[target].y) +
      ' graph units; ' + edgesFollow + ' relationship rows still listed; Reset layout offered');

    stage('L1 B5 follow another node and come back');
    const held = afterDrag[target];
    await h.click(page, other);
    await page.getByRole('region', { name: 'Graph details' }).getByRole('button', { name: 'Follow', exact: true }).click();
    await page.locator('h1').filter({ hasNotText: /^Warehouse fulfilment · fixture\/warehouse$/ }).waitFor();
    await h.settle(page);
    const followed = await nodePositions(page);
    assert.ok(!followed[target] || near(followed[target], held, 1e-6), 'The held node stays held after a follow');
    await page.getByRole('button', { name: 'Back', exact: true }).click();
    await page.locator('h1').filter({ hasText: /^Warehouse fulfilment · fixture\/warehouse$/ }).waitFor();
    await h.settle(page);
    assert.ok(near((await nodePositions(page))[target], held, 1e-6), 'The held node stays held after Back');
    pass('L1.2 B5', 'a held node keeps its position through Follow and Back', 'held position unchanged after both');

    stage('L1 B6 change direction and back');
    const direction = page.getByLabel('Direction', { exact: true });
    const viewBeforeRestart = await view(page);
    await direction.selectOption('outgoing');
    await h.settle(page);
    await direction.selectOption('both');
    await h.settle(page);
    const restarted = await nodePositions(page);
    assert.ok(near(restarted[target], held, 1e-6), 'The held node returns to its held position after the restart');
    const viewRestarted = await view(page);
    assert.ok(Math.abs(viewRestarted.zoom - viewBeforeRestart.zoom) < 1e-6 && near({ x: viewRestarted.centreX, y: viewRestarted.centreY }, { x: viewBeforeRestart.centreX, y: viewBeforeRestart.centreY }, 1e-3),
      'The viewport stays when the focus is unchanged: ' + JSON.stringify([viewBeforeRestart, viewRestarted]));
    pass('L1.3 B6', 'after two direction changes the held node returns to its held position and the viewport stays',
      'held position and viewport unchanged');

    stage('L1 B6 save a contribution in the explorer');
    const mpage = manager.page;
    await h.openEntity(mpage, keys.warehouse);
    const mShown = (await h.inView(mpage)).filter(id => id !== nodeId(keys.warehouse));
    await h.drag(mpage, mShown[0], 70, 50);
    const mHeld = (await nodePositions(mpage))[mShown[0]];
    await mpage.getByRole('button', { name: 'Inspect focus', exact: true }).click();
    const panel = mpage.getByRole('region', { name: 'Graph details' });
    await panel.getByRole('button', { name: 'Add note', exact: true }).click();
    await panel.getByLabel('Annotation text').fill('L1 temporary note ' + run);
    const [noted] = await Promise.all([h.response(mpage, 'POST', /^\/api\/contributions\/annotations$/),
      panel.getByRole('button', { name: 'Add annotation', exact: true }).click()]);
    assert.equal(noted.status(), 201);
    await track(await noted.json());
    await mpage.locator('[data-graph-save-status]').getByText('Change saved.', { exact: true }).waitFor();
    await h.settle(mpage);
    assert.ok(near((await nodePositions(mpage))[mShown[0]], mHeld, 1e-6), 'The held node stays after the contribution save');
    pass('L1.4 B6', 'a held node keeps its position when a saved contribution restarts the explorer', 'held position unchanged');

    stage('L1 B2 drag while expansion runs, then let expansion finish');
    const fresh = await login('reader');
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const focus = keys.accounting;
    await fresh.route('**/api/traverse', async route => {
      const body = route.request().postDataJSON();
      if (sameKey(body.start, focus) && !body.cursor) return route.continue();
      await gate;
      return route.continue();
    });
    await fresh.goto(origin + '/graph/' + encode(focus) + '?direction=both');
    await fresh.locator('[data-graph-edge]').first().waitFor();
    assert.equal(await text(fresh.locator('[data-graph-expansion]')), 'Filling in the graph…');
    const firstPage = (await h.inView(fresh)).filter(id => id !== nodeId(focus));
    const firstPositions = await nodePositions(fresh);
    await h.drag(fresh, firstPage[0], -80, 70);
    const dropped = (await nodePositions(fresh))[firstPage[0]];
    assert.equal(await text(fresh.locator('[data-graph-expansion]')), 'Filling in the graph…', 'Expansion was still running at the drop');
    release();
    await h.settle(fresh);
    const expanded = await nodePositions(fresh);
    assert.ok(Object.keys(expanded).length > Object.keys(firstPositions).length, 'Expansion added nodes after the drop');
    assert.ok(near(expanded[firstPage[0]], dropped, 1e-6), 'Expansion never moves the held node');
    for (const id of Object.keys(firstPositions).filter(id => id !== firstPage[0])) assert.deepEqual(expanded[id], firstPositions[id], 'Expansion moves no drawn node');
    await fresh.context().close();
    pass('L1.5 B1 B2', 'a node dragged while expansion runs stays where dropped as more hops arrive',
      Object.keys(firstPositions).length + ' nodes at the drop, ' + Object.keys(expanded).length + ' at the stop, none moved');
  });
}

// B3: shift-click and shift-drag box selection, a group drag, and plain drag on empty canvas still pans.
export async function l3({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const page = reader.page;
    stage('L3 B3 shift-click two nodes and drag one');
    await h.openEntity(page, keys.warehouse);
    const shown = await h.inView(page);
    assert.ok(shown.length >= 3, 'Three nodes are in view');
    const [a, b] = shown.filter(id => id !== nodeId(keys.warehouse));
    await h.click(page, a);
    await h.click(page, b, { shift: true });
    const before = await nodePositions(page);
    await h.drag(page, a, 60, 40);
    const after = await nodePositions(page);
    const delta = id => ({ x: after[id].x - before[id].x, y: after[id].y - before[id].y });
    assert.ok(delta(a).x > 1 && near(delta(a), delta(b), 1e-6), 'The selected nodes moved together');
    for (const id of Object.keys(before).filter(id => id !== a && id !== b)) assert.deepEqual(after[id], before[id]);
    pass('L3.1 B3', 'two shift-clicked nodes move together and keep their relative positions',
      'both moved by ' + Math.round(delta(a).x) + ', ' + Math.round(delta(a).y) + ' graph units');

    stage('L3 B3 plain drag on empty canvas pans');
    const spot = await h.emptySpot(page);
    const viewBefore = await view(page);
    const positionsBefore = await nodePositions(page);
    await page.mouse.move(spot.box.x + spot.x, spot.box.y + spot.y);
    await page.mouse.down();
    await page.mouse.move(spot.box.x + spot.x + 50, spot.box.y + spot.y + 30, { steps: 6 });
    await page.mouse.up();
    await pause(200);
    const viewAfter = await view(page);
    assert.ok(Math.hypot(viewAfter.centreX - viewBefore.centreX, viewAfter.centreY - viewBefore.centreY) > 5, 'The view panned');
    assert.deepEqual(await nodePositions(page), positionsBefore, 'Panning moves no node');
    pass('L3.2 B3', 'a plain drag on empty canvas pans and moves no node', 'centre moved, positions unchanged');

    stage('L3 B3 shift-drag a selection box and drag the boxed nodes');
    await page.mouse.click(spot.box.x + spot.x, spot.box.y + spot.y);
    // Cytoscape selects the nodes wholly inside the box, so the box is drawn around two nodes' drawn bounds. The view
    // zooms out until two whole nodes fit, whatever the window and the details panel leave of the diagram.
    const wholeNodes = async () => {
      const area = await page.locator('[data-graph-diagram]').boundingBox();
      const bounds = await page.evaluate(() => {
        const host = document.querySelector('[data-graph-diagram]');
        const cy = [host, ...host.querySelectorAll('*')].find(element => element._cyreg)._cyreg.cy;
        return Object.fromEntries(cy.nodes().map(node => [node.id(), node.renderedBoundingBox({ includeLabels: true })]));
      });
      return { bounds, visible: Object.entries(bounds).filter(([, b]) => b.x1 > 30 && b.y1 > 30 && b.x2 < area.width - 30 && b.y2 < area.height - 30) };
    };
    let { bounds, visible } = await wholeNodes();
    for (let step = 0; step < 6 && visible.length < 2; step++) {
      await page.getByRole('button', { name: 'Zoom out', exact: true }).click();
      await pause(300);
      ({ bounds, visible } = await wholeNodes());
    }
    const box = await page.locator('[data-graph-diagram]').boundingBox();
    assert.ok(visible.length >= 2, 'Two whole nodes are in view');
    const pair = visible.slice(0, 2);
    const start = { x: Math.min(...pair.map(([, b]) => b.x1)) - 10, y: Math.min(...pair.map(([, b]) => b.y1)) - 10 };
    const end = { x: Math.max(...pair.map(([, b]) => b.x2)) + 10, y: Math.max(...pair.map(([, b]) => b.y2)) + 10 };
    const boxed = Object.entries(bounds).filter(([, b]) => b.x1 >= start.x && b.y1 >= start.y && b.x2 <= end.x && b.y2 <= end.y).map(([id]) => id);
    await page.keyboard.down('Shift');
    await page.mouse.move(box.x + start.x, box.y + start.y);
    await page.mouse.down();
    await page.mouse.move(box.x + end.x, box.y + end.y, { steps: 10 });
    await page.mouse.up();
    await page.keyboard.up('Shift');
    await pause(200);
    const boxBefore = await nodePositions(page);
    await h.drag(page, boxed[0], -50, 45);
    const boxAfter = await nodePositions(page);
    const moved = Object.keys(boxBefore).filter(id => !near(boxBefore[id], boxAfter[id], 1e-6));
    assert.deepEqual(moved.sort(), [...boxed].sort(), 'Exactly the boxed nodes moved');
    pass('L3.3 B3', 'a shift-drag box selects the nodes inside it and they move together', boxed.length + ' boxed nodes moved together');
  });
}

// B4: arrow keys move a selected node by 10 graph units, Shift with an arrow by 50, and Move then click places it.
export async function l4({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const page = reader.page;
    stage('L4 B4 move a selected node with the arrow keys');
    await h.openEntity(page, keys.warehouse);
    const target = (await h.inView(page)).find(id => id !== nodeId(keys.warehouse));
    await h.click(page, target);
    await page.getByRole('region', { name: 'Graph details' }).getByRole('heading', { level: 3 }).waitFor();
    const start = (await nodePositions(page))[target];
    await page.locator('[data-graph-diagram]').focus();
    await page.keyboard.press('ArrowRight');
    await until('the arrow move', async () => (await nodePositions(page))[target].x !== start.x);
    await page.keyboard.press('Shift+ArrowDown');
    await until('the large arrow move', async () => (await nodePositions(page))[target].y !== start.y);
    const keyed = (await nodePositions(page))[target];
    assert.ok(near(keyed, { x: start.x + 10, y: start.y + 50 }, 1e-6), 'Arrow moves 10 units and Shift+arrow 50');
    await page.locator('[data-graph-reset-layout]').waitFor();
    pass('L4.1 B4', 'ArrowRight moves the selected node 10 graph units and Shift+ArrowDown 50, and it becomes held',
      'moved by ' + (keyed.x - start.x) + ', ' + (keyed.y - start.y));

    stage('L4 B4 Move then click a point');
    await page.getByRole('region', { name: 'Graph details' }).getByRole('button', { name: 'Move', exact: true }).click();
    await until('the Move prompt', async () => /^Click where to put /.test(await text(page.locator('[data-graph-move-status]'))));
    const spot = await h.emptySpot(page);
    const viewport = await withDiagram(page, 'captureViewport');
    await page.mouse.click(spot.box.x + spot.x, spot.box.y + spot.y);
    const expected = { x: (spot.x - viewport.pan.x) / viewport.zoom, y: (spot.y - viewport.pan.y) / viewport.zoom };
    await until('the placed node', async () => near((await nodePositions(page))[target], expected, 1));
    assert.match(await text(page.locator('[data-graph-move-status]')), /^Moved /);
    pass('L4.2 B4', 'Move then a click on the canvas puts the node at the clicked point', 'placed within 1 graph unit of the click');
  });
}

// Reset layout with held positions that no arrangement holds asks first (B15); Discard goes ahead.
async function resetDiscarding(page) {
  await page.locator('[data-graph-reset-layout]').click();
  await page.locator('dialog [data-graph-unsaved-discard]').click();
}

// B7: Reset layout releases every held node and Undo reset brings them back until the next move.
export async function l7({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const page = reader.page;
    stage('L7 B7 reset the layout and undo it');
    await h.openEntity(page, keys.warehouse);
    const target = (await h.inView(page)).find(id => id !== nodeId(keys.warehouse));
    await h.drag(page, target, 120, -70);
    const held = (await nodePositions(page))[target];
    await resetDiscarding(page);
    await h.settle(page);
    assert.equal(await page.locator('[data-graph-reset-layout]').count(), 0, 'Nothing is held after the reset');
    assert.ok(!near((await nodePositions(page))[target], held, 1), 'Automatic placement put the node elsewhere');
    await page.locator('[data-graph-undo-reset]').click();
    await h.settle(page);
    assert.ok(near((await nodePositions(page))[target], held, 1e-6), 'Undo reset brings the held position back');
    assert.equal(await page.locator('[data-graph-undo-reset]').count(), 0);
    pass('L7.1 B7', 'Reset layout releases the held node and Undo reset returns it', 'node released, then back at its held position');

    stage('L7 B7 Undo reset ends at the next move');
    await resetDiscarding(page);
    await h.settle(page);
    await page.locator('[data-graph-undo-reset]').waitFor();
    const again = (await h.inView(page)).find(id => id !== nodeId(keys.warehouse));
    await h.drag(page, again, 40, 40);
    await until('Undo reset to go', async () => (await page.locator('[data-graph-undo-reset]').count()) === 0);
    pass('L7.2 B7', 'Undo reset is withdrawn once the reader moves a node', 'Undo reset gone after the move');
  });
}

// B8-B12 and B28: save, the name rules, save changes, rename, the list, copy link, read-only opening by another reader,
// delete and the deleted link. Q9 by the link and list routes at another window size.
export async function l8({ login, stage, pass, run, origin, evidenceDirectory }) {
  await withArrangements({ login, stage, run, origin }, ['reader', 'manager'], async (h, { reader, manager }) => {
    const page = reader.page;
    await page.context().grantPermissions(['clipboard-read', 'clipboard-write'], { origin });
    const first = h.name('mine');
    stage('L8 B8 B28 save a new personal arrangement');
    await h.openEntity(page, keys.ecommerce);
    assert.equal(await h.pickerLabel(page), 'Automatic placement · 0 views');
    const target = (await h.inView(page)).find(id => id !== nodeId(keys.ecommerce));
    await h.drag(page, target, 70, 70);
    const drawn = await nodePositions(page);
    const savedView = await view(page);
    const saved = await h.saveAs(page, first, { owner: 'reader' });
    assert.equal(await h.pickerLabel(page), first + ' · 1 view');
    assert.equal(await text(page.locator('[data-graph-unsaved]')), '');
    const kept = await h.record(page, reader.token(), saved.id);
    assert.equal(kept.scope, 'personal');
    assert.equal(kept.direction, 'both');
    assert.deepEqual(kept.focus, keys.ecommerce);
    assert.equal(kept.positions.length, Object.keys(drawn).length, 'Every drawn entity is recorded');
    for (const position of kept.positions) assert.ok(near(position, drawn[nodeId(position.key)], 1e-6), 'Positions recorded as drawn');
    assert.ok(Math.abs(kept.viewport.zoom - savedView.zoom) < 1e-6 && Math.abs(kept.viewport.centreX - savedView.centreX) < 1e-3);
    assert.ok(kept.owner?.subject && kept.savedAt && kept.snapshotId);
    pass('L8.1 B8 B28', 'Save as makes a personal arrangement of every drawn entity, the view and the direction, and the picker names it',
      kept.positions.length + ' positions, zoom ' + kept.viewport.zoom.toFixed(2) + ', picker “' + first + ' · 1 view”');

    stage('L8 B8 a clashing name offers Pick another name or Replace');
    await h.button(page, 'data-arrangement-save-as').click();
    const dialog = page.locator('[data-arrangement-name-dialog]');
    await dialog.getByLabel('Name', { exact: true }).fill(first.toUpperCase());
    await dialog.getByRole('button', { name: 'Save arrangement', exact: true }).click();
    await until('the clash', async () => (await text(dialog.locator('[data-arrangement-dialog-status]'))).startsWith(
      'You already have an arrangement called “' + first.toUpperCase() + '”. Pick another name'), 45000,
      async () => (await text(dialog.locator('[data-arrangement-dialog-status]'))) + ' / ' + (await h.status(page)));
    await dialog.locator('[data-arrangement-replace]').waitFor();
    await dialog.locator('[data-arrangement-pick-another]').click();
    await dialog.getByLabel('Name', { exact: true }).fill('');
    await dialog.getByRole('button', { name: 'Save arrangement', exact: true }).click();
    assert.equal(await page.locator('[data-arrangement-name-dialog][open]').count(), 1, 'An empty name is not saved');
    await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();
    pass('L8.2 B8', 'a name already used, ignoring case, is refused with Pick another name and Replace; an empty name is not saved',
      'clash message shown for the upper-case name');

    stage('L8 B9 B15 save changes to the open arrangement');
    await h.drag(page, target, -40, 30);
    await until('Unsaved changes', async () => (await text(page.locator('[data-graph-unsaved]'))) === 'Unsaved changes');
    const moved = (await nodePositions(page))[target];
    const reply = await h.save(page, first);
    assert.equal(reply.status(), 200);
    const second = await h.record(page, reader.token(), saved.id);
    assert.equal(second.version, 2);
    assert.equal(second.name, first);
    assert.ok(near(second.positions.find(p => nodeId(p.key) === target), moved, 1e-6));
    assert.equal(await text(page.locator('[data-graph-unsaved]')), '');
    pass('L8.3 B9 B15', 'Save updates the open arrangement in place and clears Unsaved changes', 'version 2, same id and name');

    stage('L8 B10 rename');
    const renamed = h.name('renamed');
    await h.button(page, 'data-arrangement-rename').click();
    await dialog.getByLabel('Name', { exact: true }).fill(renamed);
    await dialog.getByRole('button', { name: 'Rename arrangement', exact: true }).click();
    await until('the rename', async () => (await h.status(page)) === 'Renamed to “' + renamed + '”.');
    assert.equal(await h.pickerLabel(page), renamed + ' · 1 view');

    stage('L8 B12 copy link');
    await h.button(page, 'data-arrangement-copy-link').click();
    const link = await page.evaluate(() => navigator.clipboard.readText());
    assert.equal(link, origin + '/graph/arrangement/' + saved.id);
    pass('L8.4 B10 B12', 'rename keeps the arrangement and Copy link gives its address', renamed + '; ' + link.replace(origin, ''));

    stage('L8 B11 the arrangements list and its filter');
    await page.goto(origin + '/graph/arrangements');
    const row = page.locator('[data-arrangement-row="' + saved.id + '"]');
    await row.waitFor();
    const cells = await row.locator('td').allInnerTexts();
    assert.equal(cells[0], renamed);
    assert.match(cells[1], /^Ecommerce · fixture\/ecommerce/);
    assert.equal(cells[2], 'Personal');
    await page.getByLabel('Search arrangements').fill('no-such-' + run);
    await page.locator('[data-arrangements-empty]').waitFor();
    await page.getByLabel('Search arrangements').fill(renamed);
    await row.waitFor();
    assert.equal(await page.locator('[data-arrangement-row]').count(), 1);
    await page.getByLabel('Search arrangements').fill('');
    await row.waitFor();
    const mList = await call(manager.page, await tokenOf(manager, origin), 'GET', '/api/arrangements?q=' + encodeURIComponent(renamed));
    assert.equal(mList.json.items.length, 0, 'Another reader never lists a personal arrangement');

    stage('L8 B11 B14 Q9 open from the list at another window size');
    await page.setViewportSize({ width: 1100, height: 760 });
    await row.getByRole('link', { name: renamed, exact: true }).click();
    await h.settle(page);
    const fidelity = [];
    const check = async (route, target) => {
      const positions = await nodePositions(target);
      const shownView = await view(target);
      const misses = second.positions.filter(p => !positions[nodeId(p.key)] || !near(positions[nodeId(p.key)], p, unitTolerance));
      const centre = Math.hypot(shownView.centreX - second.viewport.centreX, shownView.centreY - second.viewport.centreY);
      const zoom = Math.abs(shownView.zoom / second.viewport.zoom - 1);
      fidelity.push({ route, misses: misses.length, centreShift: centre, zoomChange: zoom });
      assert.equal(misses.length, 0, route + ': every saved entity within 1 unit');
      assert.ok(centre <= 1 && zoom <= 0.01, route + ': centre within 1 unit and zoom within 1%');
    };
    await check('list', page);
    await page.setViewportSize({ width: 1440, height: 1000 });

    stage('L8 B12 another reader opens the link read-only');
    const mpage = manager.page;
    await mpage.setViewportSize({ width: 900, height: 700 });
    await h.openLink(mpage, saved.id);
    await check('link', mpage);
    assert.equal(await h.button(mpage, 'data-arrangement-save').count(), 0, 'No Save on someone else\'s personal arrangement');
    assert.equal(await h.button(mpage, 'data-arrangement-rename').count(), 0);
    assert.equal(await h.button(mpage, 'data-arrangement-delete').count(), 0);
    await h.button(mpage, 'data-arrangement-save-as').waitFor();
    await mpage.setViewportSize({ width: 1440, height: 1000 });
    await saveJson(join(evidenceDirectory, 'arrangement-fidelity-standard.json'), fidelity);
    pass('L8.5 B11 B12 B14 Q9', 'the list shows and filters own arrangements only; list and link restore every position, centre and zoom at other window sizes; another reader sees it read-only',
      fidelity.map(item => item.route + ' 0 misses, centre ' + item.centreShift.toFixed(3) + ', zoom ' + (item.zoomChange * 100).toFixed(3) + '%').join('; '));

    stage('L8 B12 the link asks a signed-out visitor to sign in');
    const anonymous = await page.context().browser().newPage();
    await anonymous.goto(origin + '/graph/arrangement/' + saved.id);
    await anonymous.locator('#kc-login').or(anonymous.getByRole('button', { name: 'Sign in to the workspace', exact: true })).first().waitFor();
    await anonymous.context().close();

    stage('L8 B10 B12 delete and open the deleted link');
    await h.openLink(page, saved.id);
    const beforeDelete = await nodePositions(page);
    await h.button(page, 'data-arrangement-delete').click();
    await page.locator('[data-arrangement-delete-dialog]').getByRole('button', { name: 'Delete arrangement', exact: true }).click();
    await until('the delete', async () => (await h.status(page)) === 'Deleted “' + renamed + '”.');
    assert.deepEqual(await nodePositions(page), beforeDelete, 'Deleting leaves the view unchanged');
    await page.goto(origin + '/graph/arrangement/' + saved.id);
    await page.getByRole('alert').filter({ hasText: 'This arrangement no longer exists.' }).waitFor();
    await page.getByRole('link', { name: 'Back to search', exact: true }).waitFor();
    assert.equal(await page.locator('[data-graph-diagram]').count(), 0, 'No other graph opens');
    pass('L8.6 B10 B12', 'a signed-out visitor is asked to sign in; delete keeps the view, and the deleted link says so and offers search only',
      'sign-in shown; “This arrangement no longer exists.”');
  });
}

// B13, B18, B28 and B29: the entity route opens own latest, then the default, then automatic placement; the picker
// orders and marks the views; default marking and its refocus warning.
export async function l13({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader', 'manager'], async (h, { reader, manager }) => {
    const m = manager.page, r = reader.page;
    const focus = keys.accounting, label = 'Accounting · fixture/accounting';
    const shared = h.name('shared'), other = h.name('other'), mine = h.name('own');
    stage('L13 B16 B18 a manager shares two views and marks one as the default');
    await h.openEntity(m, focus);
    await h.drag(m, (await h.inView(m)).find(id => id !== nodeId(focus)), 60, -60);
    const defaultSaved = await h.saveAs(m, shared, { shared: true, owner: 'manager' });
    await h.button(m, 'data-arrangement-default').click();
    await until('the default mark', async () => (await h.status(m)) === 'Marked “' + shared + '” as the default for ' + label + '.');
    const defaultPositions = (await h.record(m, manager.token(), defaultSaved.id)).positions;
    await h.drag(m, (await h.inView(m)).find(id => id !== nodeId(focus)), -60, 60);
    const otherSaved = await h.saveAs(m, other, { shared: true, owner: 'manager' });

    stage('L13 B13 B28 B29 a reader opens the entity on its default');
    await h.openEntity(r, focus);
    assert.equal(await h.pickerLabel(r), shared + ' · 2 views · new or changed');
    const positions = await nodePositions(r);
    for (const p of defaultPositions) assert.ok(near(positions[nodeId(p.key)], p, unitTolerance), 'The default opens at its saved positions');
    let entries = await h.pickerEntries(r);
    assert.deepEqual(entries.map(e => e.name), [shared, other, 'Automatic placement']);
    assert.match(entries[0].text, / · Shared · Default/);
    assert.ok(entries[0].current && !entries[0].isNew && entries[1].isNew, 'The opened default is not marked; the other shared view is');
    await h.choose(r, other);
    await h.settle(r);
    entries = await h.pickerEntries(r);
    assert.ok(entries[1].current && !entries[1].isNew, 'Opening a shared view clears its mark');
    assert.equal(await h.pickerLabel(r), other + ' · 2 views');
    pass('L13.1 B13 B28 B29', 'with no own arrangement the entity opens on the default; the picker lists default, shared, Automatic placement and marks unopened shared views until opened',
      entries.map(e => e.text).join(' | '));

    stage('L13 B13 the reader\'s own latest arrangement wins');
    await h.drag(r, (await h.inView(r)).find(id => id !== nodeId(focus)), 30, 30);
    await h.saveAs(r, mine, { owner: 'reader' });
    await h.openEntity(r, focus);
    assert.equal(await h.pickerLabel(r), mine + ' · 3 views');
    entries = await h.pickerEntries(r);
    assert.deepEqual(entries.map(e => e.name), [shared, mine, other, 'Automatic placement']);
    await h.choose(r, null);
    await h.settle(r);
    assert.equal(await h.pickerLabel(r), 'Automatic placement · 3 views');
    pass('L13.2 B13 B28', 'the reader\'s own latest arrangement opens before the default, and Automatic placement is one choice away',
      entries.map(e => e.name).join(' | '));

    stage('L13 B13 following inside the explorer opens no arrangement');
    await h.openEntity(r, focus);
    const neighbour = (await h.inView(r)).find(id => id !== nodeId(focus) && id !== nodeId(keys.warehouseAccounting));
    await h.click(r, neighbour);
    await r.getByRole('region', { name: 'Graph details' }).getByRole('button', { name: 'Follow', exact: true }).click();
    await r.locator('h1').filter({ hasNotText: label }).waitFor();
    await h.settle(r);
    // The open arrangement stays open, with unsaved changes, so Save would move its focus (B15, U26); the picker counts the
    // new focus's views.
    assert.equal(await h.pickerLabel(r), mine + ' · 0 views');
    await until('Unsaved changes', async () => (await text(r.locator('[data-graph-unsaved]'))) === 'Unsaved changes');
    pass('L13.3 B13 B15', 'following an entity opens no arrangement: the open one stays, shows unsaved changes, and the picker counts the new focus\'s views', await h.pickerLabel(r));

    stage('L13 B18 mark another default, clear it, and refuse a personal one');
    await h.openLink(m, otherSaved.id);
    await h.button(m, 'data-arrangement-default').click();
    await until('the new default', async () => (await h.status(m)) === 'Marked “' + other + '” as the default for ' + label + '.');
    const listed = (await call(m, manager.token(), 'GET', '/api/arrangements?q=' + encodeURIComponent('acceptance-' + run))).json.items;
    let list;
    assert.deepEqual(listed.filter(i => i.isDefault).map(i => i.name), [other], 'Marking another default replaces the old one');
    assert.ok(listed.some(i => i.name === shared && i.scope === 'shared'), 'The old default stays shared');
    await h.button(m, 'data-arrangement-default').click();
    await until('the cleared default', async () => (await h.status(m)) === '“' + other + '” is no longer the default for ' + label + '.');
    list = (await call(m, manager.token(), 'GET', '/api/arrangements?q=' + encodeURIComponent('acceptance-' + run))).json.items;
    assert.equal(list.filter(i => i.isDefault).length, 0, 'Clearing leaves no default');
    const personal = (await call(r, reader.token(), 'GET', '/api/arrangements?q=' + encodeURIComponent(mine))).json.items[0];
    const refused = await call(m, manager.token(), 'POST', '/api/arrangements/' + personal.id + '/default', { expectedVersion: 1 });
    assert.equal(refused.status, 422, 'A personal arrangement cannot be marked');
    assert.equal(refused.json?.code, 'invalidArrangement');
    pass('L13.4 B18', 'marking another default replaces the first, clearing leaves none, and a personal arrangement cannot be marked',
      'replace, clear, personal refused with ' + refused.status);

    stage('L13 B18 saving a default with another focus warns first');
    await h.button(m, 'data-arrangement-default').click();
    await until('marked again', async () => /^Marked /.test(await h.status(m)));
    const step = (await h.inView(m)).find(id => id !== nodeId(focus) && id !== nodeId(keys.warehouseAccounting));
    await h.click(m, step);
    await m.getByRole('region', { name: 'Graph details' }).getByRole('button', { name: 'Follow', exact: true }).click();
    await m.locator('h1').filter({ hasNotText: label }).waitFor();
    await h.settle(m);
    await h.button(m, 'data-arrangement-save').click();
    const warning = m.locator('[data-arrangement-refocus-dialog]');
    await warning.locator('[data-arrangement-refocus-warning]').filter({ hasText: 'This will stop being the default for ' + label + '.' }).waitFor();
    await warning.getByRole('button', { name: 'Save arrangement', exact: true }).click();
    await until('the refocused save', async () => (await h.status(m)) === 'Saved “' + other + '”.');
    list = (await call(m, manager.token(), 'GET', '/api/arrangements?q=' + encodeURIComponent('acceptance-' + run))).json.items;
    assert.equal(list.filter(i => i.isDefault).length, 0, 'A default saved with a new focus stops being the default');
    pass('L13.5 B18', 'saving a default with a different focus warns, then it stops being the old focus\'s default', 'warning shown; no default left');
  });
}

// B15: Unsaved changes, and the dialog before opening another view, resetting or leaving.
export async function l15({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const page = reader.page;
    const focus = keys.warehouseService;
    const label = h.name('unsaved');
    stage('L15 B15 moving an open arrangement shows Unsaved changes');
    await h.openEntity(page, focus);
    await h.saveAs(page, label, { owner: 'reader' });
    const target = (await h.inView(page)).find(id => id !== nodeId(focus));
    await h.drag(page, target, 50, 50);
    await until('Unsaved changes', async () => (await text(page.locator('[data-graph-unsaved]'))) === 'Unsaved changes');
    const dialog = page.locator('dialog').filter({ has: page.locator('#graph-unsaved-title') });

    stage('L15 B15 choosing another view asks first; Cancel keeps the work');
    await h.choose(page, null);
    await dialog.locator('[data-graph-unsaved-save]').waitFor();
    for (const attribute of ['data-graph-unsaved-save-as', 'data-graph-unsaved-discard', 'data-graph-unsaved-cancel']) await dialog.locator('[' + attribute + ']').waitFor();
    const held = (await nodePositions(page))[target];
    await dialog.locator('[data-graph-unsaved-cancel]').click();
    assert.equal(await h.pickerLabel(page), label + ' · 1 view');
    assert.ok(near((await nodePositions(page))[target], held, 1e-6));

    stage('L15 B15 Reset layout asks first');
    await page.locator('[data-graph-reset-layout]').click();
    await dialog.locator('[data-graph-unsaved-cancel]').click();
    assert.ok(near((await nodePositions(page))[target], held, 1e-6));

    stage('L15 B15 leaving through a link asks first');
    await page.getByRole('link', { name: 'History', exact: true }).first().click();
    await dialog.locator('[data-graph-unsaved-cancel]').click();
    assert.match(page.url(), /\/graph\//);

    stage('L15 B15 leaving the page is covered by the browser prompt');
    // The page cancels beforeunload while there are unsaved changes; whether a prompt shows is the browser's call.
    const guarded = await page.evaluate(() => {
      const event = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(event);
      return event.defaultPrevented;
    });
    assert.equal(guarded, true, 'Leaving the page is guarded');
    let prompted = null;
    page.once('dialog', async browserDialog => { prompted = browserDialog.type(); await browserDialog.dismiss(); });
    await page.close({ runBeforeUnload: true });
    await until('the browser prompt or the close', async () => prompted || page.isClosed(), 10000);
    await pause(500);

    stage('L15 B15 Discard opens the other view');
    const again = await login('reader');
    reader.page = again;
    reader.token = bearer(again);
    await h.openEntity(again, focus);
    await h.drag(again, (await h.inView(again)).find(id => id !== nodeId(focus)), -50, 40);
    await h.choose(again, null);
    const againDialog = again.locator('dialog').filter({ has: again.locator('#graph-unsaved-title') });
    await againDialog.locator('[data-graph-unsaved-discard]').click();
    await h.settle(again);
    assert.equal(await h.pickerLabel(again), 'Automatic placement · 1 view');
    pass('L15.1 B15', 'Unsaved changes shows after a move; opening another view, Reset layout and leaving offer Save, Save as, Discard and Cancel; Cancel keeps the work; Discard proceeds; the page guards being closed or reloaded',
      'all three in-app routes asked first; the page guards unload' + (prompted ? ' and Chromium showed its ' + prompted + ' prompt' : ', and headless Chromium closed without a prompt'));
  });
}

// B16, B17, B19 and Q6: who may share, change and mark, checked on the screen and on the server.
export async function l16({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader', 'manager'], async (h, { reader, manager }) => {
    const m = manager.page, r = reader.page;
    const focus = keys.storefront;
    const shared = h.name('team'), mine = h.name('private');
    stage('L16 B19 a reader is not offered sharing or default marking');
    await h.openEntity(r, focus);
    await h.button(r, 'data-arrangement-save-as').waitFor();
    assert.equal(await h.button(r, 'data-arrangement-save-as-shared').count(), 0);
    const own = await h.saveAs(r, mine, { owner: 'reader' });
    assert.equal(await h.button(r, 'data-arrangement-default').count(), 0, 'No default marking on a personal arrangement');

    stage('L16 B16 a manager shares an arrangement; shared names are unique');
    await h.openEntity(m, focus);
    const team = await h.saveAs(m, shared, { shared: true, owner: 'manager' });
    const teamRecord = await h.record(m, manager.token(), team.id);
    assert.equal(teamRecord.scope, 'shared');
    assert.ok(teamRecord.createdBy?.subject && teamRecord.lastSavedBy?.subject);
    // #358: the realm's profile scope must put a readable name on the token, or the picker falls back to the subject.
    assert.ok(typeof teamRecord.lastSavedByName === 'string' && teamRecord.lastSavedByName.trim() &&
      teamRecord.lastSavedByName !== teamRecord.lastSavedBy.subject,
      'The save records a readable name for the manager, not their sign-in subject: ' + JSON.stringify(teamRecord.lastSavedByName));
    await h.button(m, 'data-arrangement-save-as-shared').click();
    const dialog = m.locator('[data-arrangement-name-dialog]');
    await dialog.getByLabel('Name', { exact: true }).fill(shared.toUpperCase());
    await dialog.getByRole('button', { name: 'Save arrangement', exact: true }).click();
    await until('the shared clash', async () => (await text(dialog.locator('[data-arrangement-dialog-status]'))).startsWith(
      'There is already a shared arrangement called “' + shared.toUpperCase() + '”. Pick another name'), 45000,
      async () => text(dialog.locator('[data-arrangement-dialog-status]')));
    await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();

    stage('L16 B17 the reader sees the shared arrangement read-only');
    await h.openLink(r, team.id);
    await h.button(r, 'data-arrangement-save-as').waitFor();
    for (const attribute of ['data-arrangement-save', 'data-arrangement-rename', 'data-arrangement-delete', 'data-arrangement-default']) {
      assert.equal(await h.button(r, attribute).count(), 0, attribute + ' is not offered to a reader');
    }
    const readerList = (await call(r, reader.token(), 'GET', '/api/arrangements?q=' + encodeURIComponent(shared))).json.items;
    assert.equal(readerList.length, 1);
    pass('L16.1 B16 B17 B19', 'only a manager is offered Save as shared and default marking; shared names are unique ignoring case; a reader lists shared arrangements and opens them read-only',
      'reader controls: Save as only');

    stage('L16 B19 Q6 the server refuses what the role does not allow');
    const view = teamRecord.viewport, positions = teamRecord.positions;
    const attempts = {
      'reader saves a shared arrangement': await call(r, reader.token(), 'PUT', '/api/arrangements/' + team.id, { expectedVersion: 1, focus, direction: 'both', viewport: view, positions }),
      'reader renames a shared arrangement': await call(r, reader.token(), 'POST', '/api/arrangements/' + team.id + '/rename', { expectedVersion: 1, name: h.name('taken') }),
      'reader deletes a shared arrangement': await call(r, reader.token(), 'POST', '/api/arrangements/' + team.id + '/delete', { expectedVersion: 1 }),
      'reader marks a default': await call(r, reader.token(), 'POST', '/api/arrangements/' + team.id + '/default', { expectedVersion: 1 }),
      'reader creates a shared arrangement': await call(r, reader.token(), 'POST', '/api/arrangements', { name: h.name('sneak'), scope: 'shared', focus, direction: 'both', viewport: view, positions }),
      'manager saves a reader\'s personal arrangement': await call(m, manager.token(), 'PUT', '/api/arrangements/' + own.id, { expectedVersion: 1, focus, direction: 'both', viewport: view, positions }),
      'manager renames a reader\'s personal arrangement': await call(m, manager.token(), 'POST', '/api/arrangements/' + own.id + '/rename', { expectedVersion: 1, name: h.name('taken') }),
      'manager deletes a reader\'s personal arrangement': await call(m, manager.token(), 'POST', '/api/arrangements/' + own.id + '/delete', { expectedVersion: 1 })
    };
    const signedOut = await call(r, null, 'GET', '/api/arrangements');
    for (const [what, reply] of Object.entries(attempts)) assert.equal(reply.status, 403, what);
    assert.equal(signedOut.status, 401, 'A signed-out request is refused');
    assert.equal((await h.record(m, manager.token(), team.id)).version, 1, 'Nothing changed');
    const stored = await h.record(r, reader.token(), own.id);
    const positionFields = [...new Set(stored.positions.flatMap(p => Object.keys(p)))].sort();
    assert.deepEqual(positionFields, ['key', 'x', 'y'], 'Positions hold keys and coordinates only');
    assert.deepEqual([...new Set(stored.positions.flatMap(p => Object.keys(p.key)))].sort(), ['identifier', 'kind', 'sourceId']);
    pass('L16.2 B19 Q6', 'the server refuses every share, change, rename, delete and default by a role or owner not allowed, and signed-out reads; positions store keys and coordinates only',
      Object.keys(attempts).length + ' refusals with 403, signed-out 401, record unchanged');

    stage('L16 B19 a refusal keeps the work for Save as');
    await h.openLink(m, team.id);
    await h.drag(m, (await h.inView(m)).find(id => id !== nodeId(focus)), 45, -45);
    const kept = await nodePositions(m);
    await m.route('**/api/arrangements/' + team.id, async route => {
      if (route.request().method() !== 'PUT') return route.continue();
      await route.continue({ headers: { ...route.request().headers(), authorization: reader.token() } });
    });
    await h.button(m, 'data-arrangement-save').click();
    await until('the refusal', async () => /can't|not allowed|role/i.test(await h.status(m)));
    await m.unroute('**/api/arrangements/' + team.id);
    assert.deepEqual(await nodePositions(m), kept, 'The reader\'s work stays');
    await h.button(m, 'data-arrangement-save-as').waitFor();
    pass('L16.3 B19', 'a save refused because the role has gone says why and keeps the moved positions for Save as', await h.status(m));

    stage('L16 B17 the manager renames, saves and deletes the shared arrangement');
    await h.openLink(m, team.id);
    const renamed = h.name('team-renamed');
    await h.button(m, 'data-arrangement-rename').click();
    await m.locator('[data-arrangement-name-dialog]').getByLabel('Name', { exact: true }).fill(renamed);
    await m.locator('[data-arrangement-name-dialog]').getByRole('button', { name: 'Rename arrangement', exact: true }).click();
    await until('the rename', async () => (await h.status(m)) === 'Renamed to “' + renamed + '”.');
    await h.drag(m, (await h.inView(m)).find(id => id !== nodeId(focus)), 20, 20);
    assert.equal((await h.save(m, renamed)).status(), 200);
    await h.button(m, 'data-arrangement-delete').click();
    await m.locator('[data-arrangement-delete-dialog]').getByRole('button', { name: 'Delete arrangement', exact: true }).click();
    await until('the delete', async () => (await h.status(m)) === 'Deleted “' + renamed + '”.');
    pass('L16.4 B17', 'a manager renames, saves and deletes a shared arrangement', 'renamed, saved and deleted');
  });
}

// B20: a save over a newer version is refused and offers Save as, Open newer and Replace.
export async function l20({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['manager'], async (h, { manager }) => {
    const a = manager.page, label = h.name('conflict');
    const focus = keys.warehouseService;
    stage('L20 B20 two windows open the same arrangement and the second saves first');
    await h.openEntity(a, focus);
    const saved = await h.saveAs(a, label, { shared: true, owner: 'manager' });
    const b = await login('manager');
    b.setDefaultTimeout(45000);
    await h.openLink(b, saved.id);
    const moved = (await h.inView(b)).find(id => id !== nodeId(focus));
    await h.drag(b, moved, 60, 0);
    assert.equal((await h.save(b, label)).status(), 200);
    const newer = (await nodePositions(b))[moved];

    stage('L20 B20 the first window\'s save is refused');
    await h.drag(a, (await h.inView(a)).find(id => id !== nodeId(focus)), 0, 60);
    const refused = await h.save(a, label);
    assert.equal(refused.status(), 409);
    const conflict = a.locator('dialog').filter({ has: a.locator('#arrangement-conflict-title') });
    await conflict.getByRole('heading', { name: 'This arrangement has changed since you opened it.' }).waitFor();
    for (const attribute of ['data-arrangement-conflict-save-as', 'data-arrangement-conflict-open-newer', 'data-arrangement-conflict-replace']) await conflict.locator('[' + attribute + ']').waitFor();

    stage('L20 B20 Open newer');
    await conflict.locator('[data-arrangement-conflict-open-newer]').click();
    await h.settle(a);
    assert.ok(near((await nodePositions(a))[moved], newer, unitTolerance), 'The newer version opens');
    const focusAfter = await a.evaluate(() => {
      const element = document.activeElement;
      return element && element !== document.body ? (element.getAttribute('aria-label') ?? element.textContent ?? element.tagName).trim().slice(0, 60) : 'body';
    });

    stage('L20 B20 Replace after confirming');
    await h.drag(b, moved, 0, 40);
    assert.equal((await h.save(b, label)).status(), 200);
    await h.drag(a, moved, -40, 0);
    const mine = (await nodePositions(a))[moved];
    assert.equal((await h.save(a, label)).status(), 409);
    await conflict.locator('[data-arrangement-conflict-replace]').click();
    await conflict.getByRole('heading', { name: 'Replace the newer version with your layout?' }).waitFor();
    const [replaced] = await Promise.all([h.response(a, 'PUT', /^\/api\/arrangements\/[0-9a-f-]+$/), conflict.locator('[data-arrangement-confirm-replace]').click()]);
    assert.equal(replaced.status(), 200);
    const final = await h.record(a, manager.token(), saved.id);
    assert.ok(near(final.positions.find(p => nodeId(p.key) === moved), mine, 1e-6), 'Replace saved this window\'s layout');

    stage('L20 B20 Save as from the conflict');
    await h.drag(b, moved, 10, 10);
    assert.equal((await h.save(b, label)).status(), 409);
    const bConflict = b.locator('dialog').filter({ has: b.locator('#arrangement-conflict-title') });
    await bConflict.locator('[data-arrangement-conflict-save-as]').click();
    const copy = h.name('conflict-copy');
    await b.locator('[data-arrangement-name-dialog]').getByLabel('Name', { exact: true }).fill(copy);
    const [copied] = await Promise.all([h.response(b, 'POST', /^\/api\/arrangements$/),
      b.locator('[data-arrangement-name-dialog]').getByRole('button', { name: 'Save arrangement', exact: true }).click()]);
    assert.equal(copied.status(), 201);
    h.made.set((await copied.json()).id, { id: (await copied.json()).id, owner: 'manager', shared: false });
    pass('L20.1 B20', 'a save over a newer version is refused with Save as, Open newer and Replace; each works',
      'Open newer restored the newer layout (focus then on “' + focusAfter + '”); Replace confirmed and saved; Save as made a copy');
  });
}

// B30, B22 and B23: reopening after the arrangement's entities changed, after a change elsewhere, and recognising
// entities by published identity.
export async function l30({ login, stage, pass, run, origin, track, evidenceDirectory }) {
  await withArrangements({ login, stage, run, origin }, ['reader', 'manager'], async (h, { reader, manager }) => {
    const r = reader.page, m = manager.page;
    const focus = keys.processing;
    stage('L30 B30 save an arrangement of Order processing');
    await h.openEntity(r, focus);
    const saved = await h.saveAs(r, h.name('changes'), { owner: 'reader' });
    const kept = await h.record(r, reader.token(), saved.id);
    const changeNotice = () => text(r.locator('[data-graph-arrangement-change]'));

    stage('L30 B30 an annotation on a saved entity is not a change');
    await h.openEntity(m, keys.warehouse);
    const note = await call(m, manager.token(), 'POST', '/api/contributions/annotations', { target: keys.storefront, category: 'businessExplanation', text: 'L30 note ' + run });
    assert.equal(note.status, 201, 'Annotation status');
    await track(note.json);
    await h.openLink(r, saved.id);
    assert.ok(kept.positions.some(p => sameKey(p.key, keys.storefront)), 'Storefront API is a saved entity');
    assert.equal(await changeNotice(), '');
    for (const p of kept.positions) assert.ok(near((await nodePositions(r))[nodeId(p.key)], p, unitTolerance));
    pass('L30.1 B30', 'an annotation on a saved entity is not a change: no notice, every position restored', kept.positions.length + ' positions, no notice');

    stage('L30 B30 B22 a new relationship from a saved entity in the arrangement\'s direction is a change');
    const added = await call(m, manager.token(), 'POST', '/api/contributions/relationships', {
      from: keys.storefront, to: keys.bank, meaning: { customLabel: 'L30 acceptance ' + run, explanation: 'Temporary #305 acceptance relationship ' + run }
    });
    assert.equal(added.status, 201, 'Relationship status');
    await track(added.json);
    await h.openLink(r, saved.id);
    await until('the change notice', async () => (await changeNotice()) === 'This arrangement\'s entities have changed since it was saved.');
    const reopened = await nodePositions(r);
    for (const p of kept.positions) assert.ok(near(reopened[nodeId(p.key)], p, unitTolerance), 'Saved entities stay at their saved positions');
    assert.ok(reopened[nodeId(keys.bank)], 'The new neighbour is placed');
    const state = await withDiagram(r, 'inspectState');
    const bank = state.nodes.find(n => n.id === nodeId(keys.bank));
    assert.match(bank.label, /\(new\)/, 'The new neighbour is marked as new to the arrangement');
    await r.locator('[data-graph-new-marks]').waitFor();
    await h.settle(r);
    await r.locator('[data-graph-dismiss-marks]').click();
    await until('the marks paragraph to go', async () => (await r.locator('[data-graph-new-marks]').count()) === 0);
    await pause(500);
    // What a reader sees: no node in view is marked, and each node still labelled in the diagram's model is unmarked
    // once it is brought into view.
    const markedIds = async () => (await withDiagram(r, 'inspectState')).nodes.filter(n => /\(new\)/.test(n.label)).map(n => n.id);
    const visible = new Set(await h.inView(r, 0));
    const staleInView = (await markedIds()).filter(id => visible.has(id));
    assert.deepEqual(staleInView, [], 'No node in view is still marked');
    const staleOffScreen = await markedIds();
    for (const id of staleOffScreen) {
      await withDiagram(r, 'flyTo', id);
      await until('the mark to clear in view', async () => !(await markedIds()).includes(id), 5000);
    }
    await r.screenshot({ path: join(evidenceDirectory, 'l30-after-dismiss-marks.png') });
    pass('L30.2 B30 B22', 'a relationship added to a saved entity shows the change notice, keeps saved positions, places and marks the new neighbour until dismissed',
      'notice shown; External bank placed and marked; marks dismissed' + (staleOffScreen.length ? '; ' + staleOffScreen.length + ' off-screen nodes kept the label in the diagram model until brought into view' : ''));

    stage('L30 B30 B23 saved entities no longer available are left out and counted');
    const gone = { sourceId: 'fixture/ecommerce', kind: 'node', identifier: 'https://example.test/ecommerce/graph#retired-' + run };
    const positions = [...kept.positions, { key: gone, x: 900, y: 900 }];
    const seeded = await h.seed(r, reader.token(), { label: h.name('gone'), focus, direction: 'both', view: kept.viewport, positions, owner: 'reader' });
    await h.openLink(r, seeded.id);
    await until('the count', async () => (await changeNotice()) === 'This arrangement\'s entities have changed since it was saved. 1 saved entity is no longer available.');
    assert.ok(!(await nodePositions(r))[nodeId(gone)], 'The unavailable entity is left out');
    const record = (await h.record(r, reader.token(), seeded.id));
    assert.equal(record.version, 1, 'Opening changes nothing');
    const byIdentity = await h.seed(r, reader.token(), {
      label: h.name('identity'), focus: keys.accounting, direction: 'both', view: { centreX: 0, centreY: 0, zoom: 1 },
      positions: [{ key: keys.accounting, x: 0, y: 0 }, { key: keys.warehouseAccounting, x: 400, y: 0 }], owner: 'reader'
    });
    await h.openLink(r, byIdentity.id);
    const identity = await nodePositions(r);
    assert.ok(near(identity[nodeId(keys.warehouseAccounting)], { x: 400, y: 0 }, unitTolerance) && near(identity[nodeId(keys.accounting)], { x: 0, y: 0 }, unitTolerance),
      'Two entities labelled Accounting are restored by published identity');
    pass('L30.3 B30 B23', 'an unavailable saved entity is left out and counted, the record is unchanged, and namesakes are told apart by published identity',
      'notice with 1 unavailable; Accounting · fixture/warehouse and Accounting · fixture/accounting each at its own saved position');
  });
}

// B24: an arrangement whose focus is no longer available opens no graph, shows in the list, and can be deleted.
export async function l24({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const r = reader.page;
    const gone = { sourceId: 'fixture/warehouse', kind: 'node', identifier: 'https://example.test/warehouse/graph#retired-' + run };
    stage('L24 B24 open an arrangement whose focus is gone');
    await h.openEntity(r, keys.warehouse);
    const label = h.name('no-focus');
    const seeded = await h.seed(r, reader.token(), { label, focus: gone, direction: 'both', view: { centreX: 0, centreY: 0, zoom: 1 },
      positions: [{ key: gone, x: 0, y: 0 }, { key: keys.warehouse, x: 200, y: 0 }], owner: 'reader' });
    await r.goto(origin + '/graph/arrangement/' + seeded.id);
    await r.locator('[data-graph-focus-unavailable]').filter({ hasText: 'This arrangement\'s focus is no longer available.' }).waitFor();
    assert.equal(await r.locator('[data-graph-diagram]').count(), 0, 'No graph opens');
    assert.match(await h.pickerLabel(r), new RegExp('^' + label + ' · '));
    await r.goto(origin + '/graph/arrangements');
    const row = r.locator('[data-arrangement-row="' + seeded.id + '"]');
    await row.filter({ hasText: 'Focus unavailable' }).waitFor();

    stage('L24 B24 the owner deletes it');
    await r.goto(origin + '/graph/arrangement/' + seeded.id);
    await h.button(r, 'data-arrangement-delete').click();
    await r.locator('[data-arrangement-delete-dialog]').getByRole('button', { name: 'Delete arrangement', exact: true }).click();
    await until('the delete', async () => (await h.status(r)) === 'Deleted “' + label + '”.');
    await r.getByRole('link', { name: 'Back to search', exact: true }).waitFor();
    pass('L24.1 B24', 'an arrangement whose focus is unavailable says so, opens no graph, is marked in the list and can be deleted by its owner',
      'alert shown, no diagram, list marked, deleted');
  });
}

// B25-B27 on the standard fixture: Maximise fills the window, keeps the centre, the held layout and the loaded graph;
// a resize keeps filling; Escape and Restore return the page layout, scroll and focus.
export async function l25({ login, stage, pass, run, origin }) {
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const page = reader.page;
    stage('L25 B25 maximise');
    await page.setViewportSize({ width: 1280, height: 800 });
    await h.openEntity(page, keys.warehouse);
    const target = (await h.inView(page)).find(id => id !== nodeId(keys.warehouse));
    await h.drag(page, target, 30, 30);
    await h.click(page, target);
    await page.evaluate(() => window.scrollTo(0, 120));
    const scrollBefore = await page.evaluate(() => window.scrollY);
    const before = { positions: await nodePositions(page), view: await view(page) };
    const expandedIds = (await withDiagram(page, 'inspectState')).nodes.filter(n => n.expansion === 'Expanded').map(n => n.id);
    const traversals = [];
    page.on('request', request => { if (new URL(request.url()).pathname === '/api/traverse') traversals.push(request.postDataJSON()); });
    await page.getByRole('button', { name: 'Maximise', exact: true }).click();
    await page.getByRole('button', { name: 'Restore', exact: true }).waitFor();
    await pause(600);
    const frame = await page.locator('.graph-explorer').boundingBox();
    assert.ok(Math.abs(frame.width - 1280) <= 1 && Math.abs(frame.height - 800) <= 1 && Math.abs(frame.x) <= 1 && Math.abs(frame.y) <= 1, 'The frame fills the window');
    for (const name of ['Direction']) await page.getByLabel(name, { exact: true }).waitFor();
    await h.picker(page).waitFor();
    await h.button(page, 'data-arrangement-save-as').waitFor();
    await page.locator('[data-graph-expansion]').waitFor();
    await page.getByRole('region', { name: 'Graph details' }).waitFor();
    const maximised = { positions: await nodePositions(page), view: await view(page) };
    assert.ok(Math.hypot(maximised.view.centreX - before.view.centreX, maximised.view.centreY - before.view.centreY) <= 1 && Math.abs(maximised.view.zoom - before.view.zoom) < 1e-9, 'Same centre and zoom');
    for (const [id, spot] of Object.entries(before.positions)) assert.ok(near(maximised.positions[id], spot, 1e-6), 'Nothing moved');
    const expandedBefore = new Set(expandedIds);
    assert.ok(traversals.every(body => body.cursor || !expandedBefore.has(nodeId(body.start))), 'Nothing already loaded is fetched again');

    stage('L25 B26 resize while maximised');
    await page.setViewportSize({ width: 960, height: 700 });
    await pause(600);
    const resized = await page.locator('.graph-explorer').boundingBox();
    const afterResize = await view(page);
    assert.ok(Math.abs(resized.width - 960) <= 1 && Math.abs(resized.height - 700) <= 1, 'The frame keeps filling the window');
    assert.ok(Math.hypot(afterResize.centreX - before.view.centreX, afterResize.centreY - before.view.centreY) <= 1);

    stage('L25 B27 Escape inside the picker closes the picker first, then Escape restores');
    await h.openPicker(page);
    await page.keyboard.press('Escape');
    assert.equal(await h.picker(page).getAttribute('open'), null);
    assert.equal(await page.locator('[data-graph-maximised="true"]').count(), 1, 'Still maximised after closing the picker');
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Maximise', exact: true }).waitFor();
    await pause(600);
    const focused = await page.evaluate(() => document.activeElement?.textContent?.trim());
    assert.equal(focused, 'Maximise', 'Focus returns to Maximise');
    assert.equal(await page.evaluate(() => window.scrollY), scrollBefore, 'The page scroll returns');
    const restored = await view(page);
    assert.ok(Math.hypot(restored.centreX - before.view.centreX, restored.centreY - before.view.centreY) <= 1);
    for (const [id, spot] of Object.entries(before.positions)) assert.ok(near((await nodePositions(page))[id], spot, 1e-6), 'Held layout kept');

    stage('L25 B27 a new visit starts in the normal layout');
    await page.getByRole('button', { name: 'Maximise', exact: true }).click();
    await page.getByRole('button', { name: 'Restore', exact: true }).waitFor();
    await page.getByRole('button', { name: 'Restore', exact: true }).click();
    await page.getByRole('button', { name: 'Maximise', exact: true }).click();
    await h.openEntity(page, keys.warehouse);
    assert.equal(await page.locator('[data-graph-maximised="true"]').count(), 0);
    await page.setViewportSize({ width: 1440, height: 1000 });
    pass('L25.1 B25 B26 B27', 'Maximise fills the window with the controls and details inside, keeping centre, zoom, held layout and the loaded graph; a resize keeps filling; Escape closes the picker first, then restores scroll and focus on Maximise; each visit starts normal',
      'frame 1280×800 then 960×700; centre shift ≤ 1 unit; focus on Maximise; scroll ' + scrollBefore);
  });
}

// Q5: keyboard routes through the feature, polite announcements and an axe scan of the feature's controls and dialogs.
export async function q5({ login, stage, pass, run, origin, evidenceDirectory }) {
  const require = createRequire(import.meta.url);
  const axeSource = await readFile(require.resolve('axe-core/axe.min.js'), 'utf8');
  await withArrangements({ login, stage, run, origin }, ['reader'], async (h, { reader }) => {
    const page = reader.page;
    const findings = [];
    const scan = async (where, include) => {
      await page.addScriptTag({ content: axeSource });
      const result = await page.evaluate(async include => window.axe.run({ include }, {
        runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] }
      }), include);
      findings.push({ where, violations: result.violations.map(v => ({ id: v.id, impact: v.impact, nodes: v.nodes.map(n => n.target.join(' ')) })) });
    };
    const label = h.name('keyboard');
    stage('Q5 announcements are polite live regions');
    await h.openEntity(page, keys.warehouseComponent);
    for (const selector of ['[data-arrangement-status]', '[data-graph-arrangement-notice]', '[data-graph-arrangement-change]', '[data-graph-unsaved]', '[data-graph-frame-status]', '[data-graph-move-status]']) {
      const region = page.locator(selector);
      assert.equal(await region.getAttribute('role'), 'status', selector);
      assert.equal(await region.getAttribute('aria-live'), 'polite', selector);
    }

    stage('Q5 the picker works from the keyboard');
    await page.locator('[data-view-picker] summary').focus();
    await page.keyboard.press('Enter');
    await h.picker(page).getByRole('list', { name: 'Views' }).waitFor();
    await scan('view picker open', ['[data-view-picker]']);
    await page.keyboard.press('Escape');
    assert.equal(await page.evaluate(() => document.activeElement?.matches('[data-view-picker] summary')), true, 'Escape returns focus to the picker');

    stage('Q5 Save as from the keyboard and its announcement');
    await h.button(page, 'data-arrangement-save-as').focus();
    await page.keyboard.press('Enter');
    const dialog = page.locator('[data-arrangement-name-dialog]');
    await dialog.getByLabel('Name', { exact: true }).waitFor();
    assert.equal(await page.evaluate(() => document.activeElement?.tagName), 'INPUT', 'Focus goes to the name');
    await scan('name dialog', ['[data-arrangement-name-dialog]']);
    await page.keyboard.type(label);
    const [created] = await Promise.all([h.response(page, 'POST', /^\/api\/arrangements$/), page.keyboard.press('Enter')]);
    assert.equal(created.status(), 201);
    h.made.set((await created.json()).id, { id: (await created.json()).id, owner: 'reader', shared: false });
    await until('the announced save', async () => (await h.status(page)) === 'Saved “' + label + '”.');
    assert.notEqual(await page.evaluate(() => document.activeElement?.tagName), 'BODY', 'Focus is not lost after the dialog');

    stage('Q5 a keyboard move shows Unsaved changes and the unsaved dialog is reachable');
    const target = (await h.inView(page)).find(id => id !== nodeId(keys.warehouseComponent));
    await h.click(page, target);
    await page.locator('[data-graph-diagram]').focus();
    await page.keyboard.press('ArrowLeft');
    await until('Unsaved changes', async () => (await text(page.locator('[data-graph-unsaved]'))) === 'Unsaved changes');
    await page.locator('[data-graph-reset-layout]').focus();
    await page.keyboard.press('Enter');
    const unsaved = page.locator('dialog').filter({ has: page.locator('#graph-unsaved-title') });
    await unsaved.locator('[data-graph-unsaved-cancel]').waitFor();
    assert.equal(await page.evaluate(() => document.activeElement?.hasAttribute('data-graph-unsaved-cancel')), true, 'Focus starts on Cancel');
    await scan('unsaved changes dialog', ['dialog[open]']);
    await page.keyboard.press('Escape');

    stage('Q5 Maximise and Restore keep focus');
    const maximise = page.getByRole('button', { name: 'Maximise', exact: true });
    await maximise.focus();
    await page.keyboard.press('Enter');
    await page.getByRole('button', { name: 'Restore', exact: true }).waitFor();
    assert.notEqual(await page.evaluate(() => document.activeElement?.tagName), 'BODY', 'Focus is not lost on Maximise');
    assert.equal(await text(page.locator('[data-graph-frame-status]')), 'Graph maximised', 'Entering Maximise is announced');
    await scan('maximised frame', ['.graph-explorer']);
    await page.keyboard.press('Escape');
    await maximise.waitFor();
    assert.equal(await page.evaluate(() => document.activeElement?.textContent?.trim()), 'Maximise');
    assert.equal(await text(page.locator('[data-graph-frame-status]')), 'Graph restored', 'Leaving Maximise is announced');
    await saveJson(join(evidenceDirectory, 'accessibility-305.json'), findings);
    const violations = findings.flatMap(f => f.violations.map(v => f.where + ': ' + v.id + ' (' + v.impact + ')'));
    assert.deepEqual(violations, [], 'axe WCAG 2.2 AA violations in the feature\'s controls');
    pass('Q5', 'every feature action works from the keyboard, focus is kept through dialogs and Maximise, announcements are polite live regions, and axe finds no WCAG 2.2 AA violation in the picker, dialogs or maximised frame',
      findings.length + ' scans, 0 violations');
  });
}

// Q7, first half: saves an arrangement that must survive a restart. The id is kept in the evidence directory's parent.
export async function q7save({ login, stage, pass, run, origin, evidenceDirectory }) {
  const helpers = arrangementHelpers({ origin, run, stage });
  const { reader } = await sessions(login, ['reader']);
  stage('Q7 save an arrangement to keep across a restart');
  await helpers.openEntity(reader.page, keys.ecommerceExternal);
  await helpers.drag(reader.page, (await helpers.inView(reader.page)).find(id => id !== nodeId(keys.ecommerceExternal)), 50, -30);
  const saved = await helpers.saveAs(reader.page, helpers.name('durable'), { owner: 'reader' });
  const record = await helpers.record(reader.page, reader.token(), saved.id);
  await saveJson(join(evidenceDirectory, '..', 'durable-arrangement.json'), { id: saved.id, version: record.version, positions: record.positions, run });
  pass('Q7 save', 'save an arrangement to reopen after the restart', 'saved ' + saved.id + '; restart the workspace, then run --case Q7CHECK');
}

// Q7, second half: after the restart, a fresh sign-in reopens it unchanged, then it is deleted.
export async function q7check({ login, stage, pass, run, origin, evidenceDirectory }) {
  const kept = JSON.parse(await readFile(join(evidenceDirectory, '..', 'durable-arrangement.json'), 'utf8'));
  const helpers = arrangementHelpers({ origin, run, stage });
  const { reader } = await sessions(login, ['reader']);
  stage('Q7 reopen the arrangement after the restart');
  await helpers.openLink(reader.page, kept.id);
  const positions = await nodePositions(reader.page);
  for (const p of kept.positions) assert.ok(near(positions[nodeId(p.key)], p, unitTolerance));
  const record = await helpers.record(reader.page, reader.token(), kept.id);
  assert.equal(record.version, kept.version);
  const removed = await call(reader.page, reader.token(), 'POST', '/api/arrangements/' + kept.id + '/delete', { expectedVersion: record.version });
  assert.equal(removed.status, 204);
  pass('Q7 check', 'after the restart a fresh sign-in reopens the arrangement unchanged', kept.positions.length + ' positions restored, version ' + record.version + '; deleted');
}
