import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import oxigraph from 'oxigraph';
import { runCli } from '../src/cli.mjs';
import { buildBundle } from '../src/workspace/bundle.mjs';
import { withoutNetwork } from './fixtures/isolated.mjs';
import { setup } from './fixtures/representative/setup.mjs';

const QUERIES = [...readFileSync(new URL('../docs/source-graphs.md', import.meta.url), 'utf8').matchAll(/```sparql\n([\s\S]*?)```/g)].map((match) => match[1]);
const KIT = 'https://ontology-kit.dev/schema#';
const sourceOf = (graph) => decodeURIComponent(graph.split(':')[3]).replace('fixture/', '');

function ask(divisionRoot) {
  const store = new oxigraph.Store();
  for (const name of ['combined.nq', 'graphs.nq']) store.load(readFileSync(join(divisionRoot, 'dist', name), 'utf8'), { format: 'application/n-quads' });
  return QUERIES.map((query) => store.query(query).map((row) => Object.fromEntries([...row].map(([name, value]) => [name, name === 'graph' ? sourceOf(value.value) : value.value]))));
}
const table = (rows, ...names) => rows.map((row) => names.map((name) => row[name])).sort();

function checkAnswers(answers) {
  assert.equal(answers.length, 6);
  const [talksTo, decisions, inferred, areas, denotes, claims] = answers;
  assert.deepEqual(table(talksTo, 'target', 'text'), [
    ['Email and SMS provider', '- The Checkout service sends customer messages through the Email and SMS provider.'],
    ['Order event publisher', '- The Checkout service writes order events to the outbox read by the Order event publisher.'],
    ['Orders database', '- The Checkout service writes payments to the Orders database.'],
    ['Payment gateway', '- The Checkout service calls the Payment gateway to authorise and capture cards.'],
  ]);
  assert.deepEqual(table(decisions, 'decision', 'target').map(([decision, target]) => [decision.slice(0, 8), target]),
    [['ADR 0001', 'Warehouse service'], ['ADR 0002', 'Warehouse service'], ['ADR 0003', 'Carrier integration adapter']]);
  assert.deepEqual(table(inferred, 'graph', 'from', 'to'), [
    ['accounting', 'Month-end close', 'Revenue recognition'],
    ['ecommerce', 'Refund handling', 'Accounting ledger'],
    ['ecommerce', 'Storefront API', 'Address lookup service'],
    ['warehouse', 'Returns receiving', 'Accounting'],
  ]);
  assert.ok(inferred.every((row) => row.text.includes(row.from)));
  assert.deepEqual(table(areas, 'graph', 'area', 'status'), [
    ['accounting', 'private/**', `${KIT}excluded`], ['accounting', 'src/accounting/legacy_vat/**', `${KIT}unknown`],
    ['ecommerce', 'private/**', `${KIT}excluded`], ['ecommerce', 'src/legacy/**', `${KIT}unknown`],
    ['warehouse', 'private/**', `${KIT}excluded`], ['warehouse', 'scripts/**', `${KIT}unknown`],
  ]);
  assert.deepEqual(table(denotes, 'graph', 'label'), [['ecommerce', 'Order processing'], ['warehouse', 'Order intake']]);
  assert.deepEqual(table(claims, 'graph', 'assertion').map(([graph, assertion]) => [graph, assertion.split('#')[1]]), [
    ['ecommerce', 'a-checkout-orchestration-to-component'], ['ecommerce', 'a-component-contains-order-placed-publisher'],
    ['ecommerce', 'a-component-contains-order-repository'], ['ecommerce', 'a-component-contains-order-service'],
    ['ecommerce', 'a-component-to-outbox-relay'], ['ecommerce', 'contains-container'],
    ['warehouse', 'a-container-contains-order-intake'], ['warehouse', 'a-order-intake-to-component'],
  ]);
  assert.equal(claims.find((row) => row.assertion.endsWith('#a-order-intake-to-component')).text, '- Order intake hands each new fulfilment order to Fulfilment processing.');
}

test('B6, B7, B8, B16, Q2: the documented queries answer from a clone alone, and still do after Warehouse is retired and deleted', async () => {
  const directory = mkdtempSync(join(tmpdir(), 'source-graph-questions-'));
  try {
    const { divisionRoot, checkouts } = await setup(join(directory, 'linked'), { profile: 'linked' });
    const answers = await withoutNetwork(() => ask(divisionRoot));
    checkAnswers(answers);

    const manifest = join(divisionRoot, 'sources.json');
    writeFileSync(manifest, JSON.stringify({ ...JSON.parse(readFileSync(manifest, 'utf8')), retired: ['fixture/warehouse'] }));
    rmSync(checkouts.get('fixture/warehouse'), { recursive: true });
    const flags = [...checkouts].filter(([id]) => id !== 'fixture/warehouse').flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
    await withoutNetwork(async () => {
      for (const command of ['build', 'check']) await runCli([command, ...flags], { root: divisionRoot });
    });
    const git = (...args) => execFileSync('git', args, { cwd: divisionRoot, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
    git('commit', '-qam', 'Retire Warehouse');
    for (const checkout of checkouts.values()) rmSync(checkout, { recursive: true, force: true });
    await withoutNetwork(() => {
      assert.deepEqual(ask(divisionRoot), answers);
      const commit = git('rev-parse', 'HEAD'), bundle = buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit });
      assert.ok(bundle.manifest.sources.every((source) => source.graphStatus === 'available'));
    });
  } finally { rmSync(directory, { recursive: true, force: true }); }
});

test('Q2: the isolation used above refuses a clone and a connection', async () => {
  await withoutNetwork(async () => {
    assert.throws(() => execFileSync('git', ['ls-remote', 'https://example.invalid/x.git'], { stdio: 'pipe' }), /not allowed|protocol/i);
    await assert.rejects(fetch('https://example.invalid/'));
  });
});
