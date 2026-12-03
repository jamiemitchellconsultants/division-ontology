import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

export const taskDigest = bytes => createHash('sha256').update(bytes).digest('hex');

export function score({ follows, backs, distance, reached }) {
  return { follows, backs, distance, excess: Math.max(0, follows + backs - distance), reachedTarget: Boolean(reached) };
}

export function compare(baseline, wide) {
  if (baseline.taskDigest !== wide.taskDigest) throw new Error('The task sets differ, so the runs cannot be compared');
  if (baseline.snapshot !== wide.snapshot) throw new Error('The fixture snapshots differ, so the runs cannot be compared');
  return wide.tasks.map(task => {
    const before = baseline.tasks.find(item => item.id === task.id);
    if (!before) throw new Error('The baseline has no task ' + task.id);
    return { ...task, baselineExcess: before.excess, excessMinusBaseline: task.excess - before.excess };
  });
}

export function breadthFirst(edges, from, to) {
  const next = new Map();
  for (const [a, b] of edges) {
    next.set(a, [...(next.get(a) ?? []), b]);
    next.set(b, [...(next.get(b) ?? []), a]);
  }
  const seen = new Map([[from, 0]]);
  const queue = [from];
  while (queue.length) {
    const node = queue.shift();
    if (node === to) return seen.get(node);
    for (const other of next.get(node) ?? []) if (!seen.has(other)) { seen.set(other, seen.get(node) + 1); queue.push(other); }
  }
  return null;
}

const encode = key => Buffer.from(JSON.stringify(key)).toString('base64url');
const nodeId = key => 'n:' + encode({ sourceId: key.sourceId, kind: key.kind, identifier: key.identifier });
const qualified = ref => ref.label + ' · ' + ref.source;
const sameKey = (a, b) => a?.sourceId === b.sourceId && a?.kind === b.kind && a?.identifier === b.identifier;
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));

async function until(description, condition, timeoutMs = 60000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const value = await condition();
    if (value) return value;
    await pause(100);
  }
  throw new Error('Timed out: ' + description);
}

const diagram = (page, action, ...args) => page.evaluate(async ({ action, args }) => {
  const host = document.querySelector('[data-graph-diagram]');
  if (!host) return null;
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  return bridge.diagramFor(host)?.[action](...args) ?? null;
}, { action, args });

async function openStart(page, origin, task) {
  const href = 'graph/' + encode(task.start.key);
  await page.goto(origin);
  const link = page.getByRole('region', { name: 'Search results' }).locator('a[href="' + href + '"]').first();
  await page.getByRole('searchbox', { name: 'Semantic search' }).fill(task.start.label);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  const found = await link.waitFor({ timeout: 15000 }).then(() => true, () => false);
  if (found) await link.click();
  else await page.goto(origin + '/' + href);
  await page.getByRole('heading', { level: 1, name: qualified(task.start), exact: true }).waitFor();
  return found ? 'search' : 'direct';
}

function detailKey(page) {
  return page.waitForResponse(reply => new URL(reply.url()).pathname === '/api/entities/detail' && reply.request().method() === 'POST',
    { timeout: 10000 }).then(async reply => (await reply.json()).entity?.key ?? null, () => null);
}

export async function runFalseClicks({ page, origin, snapshot, revision, tasksBytes, baselineFile, baseline, stage, pass, result, evidence, errors, readBaseline }) {
  const taskSet = JSON.parse(tasksBytes.toString('utf8'));
  const digest = taskDigest(tasksBytes);
  await page.addInitScript(() => {
    window.__clicks = { follow: 0, back: 0 };
    document.addEventListener('click', event => {
      const button = event.target.closest?.('button, a');
      if (!button) return;
      if (button.hasAttribute('data-graph-follow')) window.__clicks.follow++;
      else if (button.textContent.trim() === 'Back') window.__clicks.back++;
    }, true);
  });
  const run = { schemaVersion: 1, mode: baseline ? 'baseline' : 'wide', taskDigest: digest, snapshot, revision: revision ?? null, tasks: [] };
  for (const task of taskSet.tasks) {
    stage((baseline ? 'baseline ' : 'wide view ') + task.id);
    const started = Date.now();
    try {
      const via = await openStart(page, origin, task);
      let key = null, shown = false;
      if (baseline) {
        for (const choice of task.choices) {
          const name = choice.label + ' · ' + choice.sourceId;
          await page.getByRole('button', { name: 'Follow ' + name, exact: true }).click();
          await page.getByRole('heading', { level: 1, name, exact: true }).waitFor();
        }
        const pending = detailKey(page);
        await page.getByRole('button', { name: 'Inspect focus', exact: true }).click();
        key = await pending;
      } else {
        await until('the first stop', async () => /^(The visible area is loaded|Everything reachable|The graph has reached)/
          .test(await page.locator('[data-graph-expansion]').innerText()));
        const id = nodeId(task.target.key);
        await page.locator('[data-graph-diagram]').scrollIntoViewIfNeeded();
        const at = async () => {
          const box = await page.locator('[data-graph-diagram]').boundingBox();
          const spot = await diagram(page, 'renderedPosition', id);
          return spot && { x: box.x + spot.x, y: box.y + spot.y };
        };
        let spot = await at();
        assert.ok(spot, 'The target must be drawn in the wide view');
        const visible = async () => {
          const box = await page.locator('[data-graph-diagram]').boundingBox();
          const point = await at();
          return point.x > box.x + 40 && point.x < box.x + box.width - 40 && point.y > box.y + 40 && point.y < box.y + box.height - 40;
        };
        for (let notch = 0; notch < 40 && !(await visible()); notch++) {
          const box = await page.locator('[data-graph-diagram]').boundingBox();
          const centre = { x: box.x + box.width / 2, y: box.y + box.height / 2 };
          const here = await at();
          const reach = { x: box.width / 2 - 60, y: box.height / 2 - 60 };
          const dx = Math.max(-reach.x, Math.min(reach.x, centre.x - here.x));
          const dy = Math.max(-reach.y, Math.min(reach.y, centre.y - here.y));
          if (notch % 2 === 0) {
            await page.mouse.move(centre.x, centre.y);
            await page.mouse.wheel(0, 300);
          } else {
            // A drag that starts on a node does not pan the canvas.
            const from = {
              x: dx > 0 ? box.x + 20 : box.x + box.width - 20,
              y: dy > 0 ? box.y + 20 : box.y + box.height - 20
            };
            await page.mouse.move(from.x, from.y);
            await page.mouse.down();
            await page.mouse.move(from.x + dx, from.y + dy, { steps: 8 });
            await page.mouse.up();
          }
          await pause(150);
        }
        assert.ok(await visible(), 'The target must come into view by zooming out and panning');
        spot = await at();
        for (let notch = 0; notch < 20; notch++) {
          if ((await diagram(page, 'captureViewport')).zoom >= 0.8) break;
          await page.mouse.move(spot.x, spot.y);
          await page.mouse.wheel(0, -300);
          await pause(150);
          spot = await at();
        }
        assert.ok((await diagram(page, 'captureViewport')).zoom >= 0.8, 'The label must be readable');
        const pending = detailKey(page);
        spot = await at();
        await page.mouse.click(spot.x, spot.y);
        await page.getByRole('region', { name: 'Graph details', exact: true }).waitFor();
        key = await pending;
        await page.getByRole('heading', { level: 1, name: qualified(task.start), exact: true }).waitFor();
        if (key === null) {
          const details = page.getByRole('region', { name: 'Graph details', exact: true });
          shown = await details.getByText(task.target.label).first().isVisible() && await details.getByText(task.target.source).first().isVisible();
        }
      }
      const clicks = await page.evaluate(() => window.__clicks);
      const reached = baseline ? sameKey(key, task.target.key) : (key === null ? shown : sameKey(key, task.target.key));
      run.tasks.push({ id: task.id, reader: task.reader, start: via, ...score({ follows: clicks.follow, backs: clicks.back, distance: task.distance, reached }),
        verifiedKey: key !== null, verifiedByDetails: key === null && shown, elapsedMs: Date.now() - started });
    } catch (error) {
      run.tasks.push({ id: task.id, reader: task.reader, ...score({ follows: 0, backs: 0, distance: task.distance, reached: false }),
        verifiedKey: false, elapsedMs: Date.now() - started, error: error.message.split('\n')[0] + ' (' + (error.stack?.match(/false-clicks\.mjs:\d+/)?.[0] ?? '?') + ')' });
    }
  }
  const failed = run.tasks.filter(task => !task.reachedTarget);
  if (baseline) await evidence(baselineFile, run);
  else await evidence('false-clicks-wide.json', { ...run, comparison: readBaseline ? compare(await readBaseline(), run) : null });
  if (failed.length) {
    result('FAIL', 'false clicks', 'every task reaches its target', failed.map(task => task.id + (task.error ? ' (' + task.error + ')' : '')).join('; '));
    errors.push(new Error('A task did not reach its target'));
  } else {
    pass('false clicks', 'every task reaches its target (' + (baseline ? 'door-to-door baseline' : 'wide view') + ')',
      run.tasks.map(task => task.id + ': ' + task.follows + ' follows, ' + task.backs + ' backs, excess ' + task.excess).join('; '));
  }
  return run;
}
