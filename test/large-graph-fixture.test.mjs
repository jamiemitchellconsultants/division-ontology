import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';

const generator = 'deploy/workspace/graph-regression/seed-large-graph-fixture.mjs';
const start = 'https://example.test/landscape/graph#Start';

async function generate(t, seed = '17') {
  const root = await mkdtemp(join(tmpdir(), 'graph-landscape-'));
  t.after(() => rm(root, { recursive: true, force: true }));
  const id = execFileSync(process.execPath, [generator, join(root, 'checkouts'), join(root, 'bundle'), '--seed', seed],
    { encoding: 'utf8' }).trim();
  assert.match(id, /^[0-9a-f]{64}$/);
  const manifest = await readFile(join(root, 'bundle', 'manifests', id + '.json'), 'utf8');
  const files = JSON.parse(manifest).files;
  const turtle = files.find(f => f.role === 'graphTurtle');
  const projection = files.find(f => f.role === 'projection');
  assert.ok(turtle && projection);
  return {
    id, manifest,
    turtle: await readFile(join(root, 'bundle', 'blobs', turtle.sha256), 'utf8'),
    projection: JSON.parse(await readFile(join(root, 'bundle', 'blobs', projection.sha256), 'utf8'))
  };
}

test('two independent checkouts produce identical landscape manifests and Turtle', async t => {
  const first = await generate(t);
  const second = await generate(t);
  assert.deepEqual({ id: first.id, manifest: first.manifest, turtle: first.turtle },
    { id: second.id, manifest: second.manifest, turtle: second.turtle });
});

test('a different seed changes the fixture bytes', async t => {
  const a = await generate(t, '17');
  const b = await generate(t, '18');
  assert.notEqual(a.turtle, b.turtle);
  assert.notEqual(a.id, b.id);
});

test('the landscape has the specified reach, hubs and islands', async t => {
  const { projection } = await generate(t);
  const id = key => key.sourceId + '|' + key.identifier;
  const out = new Map();
  for (const edge of projection.edges) {
    if (edge.key.sourceId !== 'fixture/synthetic-landscape') continue;
    const list = out.get(id(edge.from)) ?? [];
    list.push(id(edge.to));
    out.set(id(edge.from), list);
  }
  const nodes = projection.entities.filter(e => e.key.kind === 'node' && e.key.sourceId === 'fixture/synthetic-landscape').map(e => id(e.key));
  const root = 'fixture/synthetic-landscape|' + start;
  assert.ok(nodes.includes(root));
  const reach = limit => {
    const seen = new Set([root]);
    const queue = [root];
    while (queue.length) for (const next of (out.get(queue.shift()) ?? []).slice(0, limit)) {
      if (!seen.has(next)) { seen.add(next); queue.push(next); }
    }
    return seen;
  };
  assert.ok(reach(Infinity).size - 1 >= 2000);
  assert.equal([...out.values()].filter(list => list.length === 150).length, 3);
  const unreachable = nodes.filter(node => !reach(Infinity).has(node));
  assert.equal(unreachable.length, 50);
  assert.ok(reach(100).size - 1 > 1500);
});
