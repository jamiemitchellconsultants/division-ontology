import test from 'node:test';
import assert from 'node:assert/strict';
import { loadSourceGraph } from '../src/c4/graph.mjs';
import { projectSourceUsage } from '../src/usage.mjs';
import { G, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const files = () => usageGraphFiles({ uncoveredEvidence: true });
const config = (files) => JSON.parse(files['ontology.config.json']);

function withSource(sourceFiles, run) {
  const source = createGraphSource(sourceFiles);
  try { return run(source); } finally { source.cleanup(); }
}

test('C4 views and impact are unchanged: by default the loader still refuses evidence outside covered areas', () => {
  withSource(files(), (source) => {
    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()) }), /evidence path is not covered/);
  });
});

test('ADR 0064: with allowUncoveredEvidence the loader keeps uncovered evidence and still verifies it', () => {
  withSource(files(), (source) => {
    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()), allowUncoveredEvidence: true });
    assert.equal(graph.status, 'available');
    assert.equal(graph.evidence.get(G + 'e-vendor').path, 'vendor/lib.ts');
  });
  const tampered = { ...files(), 'vendor/lib.ts': 'changed after the graph was written\n' };
  withSource(tampered, (source) => {
    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(tampered), allowUncoveredEvidence: true }), /evidence blob mismatch/);
  });
});

test('B7, B16: the projection filters evidence outside covered areas instead of refusing the graph', () => {
  const lines = [];
  const usage = withSource(files(), (source) => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
  assert.equal(usage.status, 'available');
  assert.equal(usage.reason, null);
  const mixed = usage.records.find((record) => record.id === G + 'a-own-relationship');
  assert.deepEqual(mixed.evidence.map((entry) => entry.path), ['src/orders-api.ts', 'src/orders-api.ts'], 'the uncovered entry is dropped');
  assert.equal(usage.records.find((record) => record.id === G + 'a-vendored'), undefined, 'an assertion with no covered evidence is left out');
  assert.deepEqual(usage.leftOut, { inferred: 2, noUsageKind: 1, noCoveredEvidence: 1 });
  assert.ok(usage.records.every((record) => record.evidence.every((entry) => !entry.path.startsWith('vendor/'))));
  assert.deepEqual(lines, ['coverage: dropped 1 evidence entry outside covered areas']);
});

test('B7: a fully covered graph writes no coverage line', () => {
  const lines = [];
  withSource(usageGraphFiles(), (source) => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
  assert.deepEqual(lines, []);
});
