import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, existsSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setup, teardown } from '../test/fixtures/representative/setup.mjs';
import { loadSnapshot } from '../src/c4/snapshot.mjs';
import { loadRegistries } from '../src/c4/registry.mjs';
import { runC4Cli } from '../src/c4/cli.mjs';
import { runCli } from '../src/cli.mjs';

test('representative fixture builds a catalog and supported cross-source graph, then removes its own files', async () => {
  const parent = mkdtempSync(join(tmpdir(), 'division-representative-test-'));
  const root = join(parent, 'fixture');
  try {
    const f = await setup(root);
    const overrides = [...f.checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
    await runCli(['check', ...overrides], { root: f.divisionRoot });
    const catalog = JSON.parse(readFileSync(join(f.divisionRoot, 'dist/catalog.json')));
    assert.equal(catalog.sources.length, 3);
    assert.ok(catalog.concepts.length >= 20);
    const snapshot = loadSnapshot({ divisionRoot: f.divisionRoot, catalogCommit: f.commit, checkouts: f.checkouts });
    const registry = loadRegistries({ divisionRoot: f.divisionRoot, registryCommit: f.commit, snapshot });
    assert.equal(registry.bindings.length, 2);
    assert.deepEqual(registry.gaps, []);
    assert.ok([...snapshot.sources.values()].every(s => s.graphState.status === 'available'));
    const args = ['--catalog-commit', f.commit, '--registry-commit', f.commit, ...overrides, '--output', join(root, 'output')];
    assert.equal(await runC4Cli(['paths', ...args, '--start', 'fixture/ecommerce=https://example.test/ecommerce/graph#system'], { cwd: f.divisionRoot }), 0);
    const paths = JSON.parse(readFileSync(join(root, 'output/paths.json')));
    assert.ok(paths.paths.some(path => path.steps.filter(step => step.type === 'binding').length === 2));
    assert.ok(paths.gaps.some(gap => gap.code === 'coverage-unknown'));
    assert.throws(() => teardown(parent));
    await assert.rejects(setup(root), /EEXIST/);
    teardown(root);
    assert.equal(existsSync(root), false);
    assert.equal(existsSync(parent), true);
  } finally { rmSync(parent, { recursive: true, force: true }); }
});

test('representative fixture rejects an unknown profile', async () => {
  const parent = mkdtempSync(join(tmpdir(), 'division-representative-test-'));
  try {
    await assert.rejects(setup(join(parent, 'fixture'), { profile: 'production' }), /Unknown fixture profile/);
    assert.equal(existsSync(join(parent, 'fixture')), false);
  } finally { rmSync(parent, { recursive: true, force: true }); }
});

test('demo profile adds realistic content that every C4 level can show', async () => {
  const parent = mkdtempSync(join(tmpdir(), 'division-representative-demo-'));
  const root = join(parent, 'fixture');
  try {
    const f = await setup(root, { profile: 'demo' });
    const overrides = [...f.checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
    await runCli(['check', ...overrides], { root: f.divisionRoot });
    const catalog = JSON.parse(readFileSync(join(f.divisionRoot, 'dist/catalog.json')));
    assert.equal(catalog.sources.length, 3);
    assert.ok(catalog.concepts.length >= 90);
    assert.ok(catalog.relations.length >= 40);

    const snapshot = loadSnapshot({ divisionRoot: f.divisionRoot, catalogCommit: f.commit, checkouts: f.checkouts });
    for (const source of snapshot.sources.values()) {
      assert.equal(source.graphState.status, 'available');
      assert.equal(source.graphState.schemaVersion, 2);
      const kinds = [...source.graphState.nodes.values()].map(node => node.kind);
      for (const kind of ['decision', 'behaviour', 'source-symbol']) assert.ok(kinds.includes('https://ontology-kit.dev/schema#' + kind), `${source.id} has a ${kind}`);
      assert.ok(kinds.includes('https://example.test/person'), `${source.id} has people`);
    }
    const registry = loadRegistries({ divisionRoot: f.divisionRoot, registryCommit: f.commit, snapshot });
    assert.deepEqual(registry.gaps, []);
    assert.equal(registry.bindings.length, 4);
    assert.ok(registry.mappings.length >= 80);

    const args = name => ['--catalog-commit', f.commit, '--registry-commit', f.commit, ...overrides, '--output', join(root, 'output', name)];
    const run = async (name, ...rest) => assert.equal(await runC4Cli([...rest, ...args(name)], { cwd: f.divisionRoot }), 0);
    const node = (source, id) => `fixture/${source}=https://example.test/${source}/graph#${id}`;

    for (const source of ['ecommerce', 'warehouse', 'accounting']) {
      await run(source, 'view', '--focus', node(source, 'system'), '--level', 'container');
      const view = JSON.parse(readFileSync(join(root, 'output', source, 'view-container.json')));
      const inside = view.items.filter(item => item.insideBoundary);
      assert.ok(inside.length >= 7, `${source} has at least seven containers`);
      assert.ok(inside.every(item => item.role === 'container'));
      assert.ok(view.items.some(item => item.role === 'person'));
      // Components link to components in other containers, so they never leak into a container view.
      assert.ok(view.items.every(item => item.role !== 'component'), `${source} container view has no components`);
    }
    const shop = JSON.parse(readFileSync(join(root, 'output/ecommerce/view-container.json')));
    assert.ok(shop.edges.some(edge => edge.basis === 'inferred'));

    await run('code', 'view', '--focus', node('warehouse', 'dispatch'), '--level', 'code');
    const code = JSON.parse(readFileSync(join(root, 'output/code/view-code.json')));
    assert.deepEqual(code.items.map(item => item.label).sort(), ['ManifestBuilder', 'ShipmentDispatcher']);
    assert.ok(code.items.every(item => item.evidence[0].path.startsWith('src/')));

    await run('paths', 'paths', '--start', node('ecommerce', 'system'));
    const paths = JSON.parse(readFileSync(join(root, 'output/paths/paths.json')));
    assert.ok(paths.paths.some(path => path.steps.filter(step => step.type === 'binding').length === 2));
    assert.ok(paths.gaps.some(gap => gap.code === 'coverage-unknown' && gap.selector === 'src/legacy/**'));
    assert.ok(!paths.gaps.some(gap => gap.selector === 'src/**'), 'demo code is covered');

    teardown(root);
    assert.equal(existsSync(root), false);
  } finally { rmSync(parent, { recursive: true, force: true }); }
});
