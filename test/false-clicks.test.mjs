import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { breadthFirst, compare, score, taskDigest } from '../deploy/workspace/graph-regression/false-clicks.mjs';

const tasksPath = new URL('../deploy/workspace/graph-regression/false-click-tasks.json', import.meta.url);

test('excess counts follows and backs beyond the distance and is never negative', () => {
  assert.equal(score({ follows: 4, backs: 1, distance: 3, reached: true }).excess, 2);
  assert.equal(score({ follows: 0, backs: 0, distance: 3, reached: true }).excess, 0);
  const missed = score({ follows: 0, backs: 0, distance: 3, reached: false });
  assert.equal(missed.excess, 0);
  assert.equal(missed.reachedTarget, false);
});

test('mismatched task digests or snapshots invalidate a comparison', () => {
  const run = { taskDigest: 'a', snapshot: 's', tasks: [{ id: 't', excess: 1 }] };
  assert.deepEqual(compare({ ...run, tasks: [{ id: 't', excess: 3 }] }, run)[0].excessMinusBaseline, -2);
  assert.throws(() => compare({ ...run, taskDigest: 'b' }, run), /task sets differ/);
  assert.throws(() => compare({ ...run, snapshot: 'x' }, run), /snapshots differ/);
});

test('the frozen tasks have the distances stated, checked on the pinned projection', async t => {
  const root = await mkdtemp(join(tmpdir(), 'false-clicks-'));
  t.after(() => rm(root, { recursive: true, force: true }));
  const id = execFileSync(process.execPath, ['src/workspace/seed-fixture.mjs', join(root, 'checkouts'), join(root, 'bundle')], { encoding: 'utf8' }).trim();
  const manifest = JSON.parse(await readFile(join(root, 'bundle', 'manifests', id + '.json'), 'utf8'));
  const blob = manifest.files.find(file => file.role === 'projection');
  const projection = JSON.parse(await readFile(join(root, 'bundle', 'blobs', blob.sha256), 'utf8'));
  const node = key => key.sourceId + '|' + key.identifier;
  const edges = projection.edges.map(edge => [node(edge.from), node(edge.to)]);
  const { tasks } = JSON.parse(await readFile(tasksPath, 'utf8'));
  assert.equal(tasks.length, 4);
  for (const task of tasks) {
    assert.equal(breadthFirst(edges, node(task.start.key), node(task.target.key)), task.distance, task.id);
    assert.equal(task.choices.length, task.distance);
  }
  assert.match(taskDigest(await readFile(tasksPath)), /^[0-9a-f]{64}$/);
});
