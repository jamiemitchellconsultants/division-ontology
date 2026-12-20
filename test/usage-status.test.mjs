import test from 'node:test';
import assert from 'node:assert/strict';
import { projectSourceUsage } from '../src/usage.mjs';
import { InfrastructureError } from '../src/errors.mjs';
import { createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const consent = { ok: true };

function project(files) {
  const source = createGraphSource(files);
  const lines = [];
  try {
    return { usage: projectSourceUsage({ checkout: source.dir, commit: source.commit, consent, log: (line) => lines.push(line) }), lines };
  } finally { source.cleanup(); }
}

const withConfig = (sourceGraph) => ({ ...usageGraphFiles(), 'ontology.config.json': JSON.stringify({ sourceGraph }) });
const empty = (status, reason) => ({ status, reason, leftOut: null, nodes: [], records: [] });

test('B16: a source graph that is not enabled is unavailable', () => {
  assert.deepEqual(project(withConfig({ enabled: false })).usage, empty('unavailable', 'graph-not-enabled'));
});

test('B16: a source with no ontology.config.json is unavailable', () => {
  const files = usageGraphFiles();
  delete files['ontology.config.json'];
  assert.deepEqual(project(files).usage, empty('unavailable', 'graph-not-enabled'));
});

test('B16: an enabled graph that is absent at the commit is unavailable', () => {
  const files = usageGraphFiles();
  delete files['graph/graph.ttl'];
  assert.deepEqual(project(files).usage, empty('unavailable', 'graph-absent'));
});

const invalidCases = {
  'invalid Turtle': () => ({ ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' }),
  'invalid ontology.config.json': () => ({ ...usageGraphFiles(), 'ontology.config.json': '{ not json' }),
  'an evidence blob that does not match its file': () => ({ ...usageGraphFiles(), 'src/symbols.ts': 'changed after the graph was written\n' }),
  'evidence outside covered areas (B7)': () => usageGraphFiles({ uncoveredEvidence: true }),
};
for (const [name, files] of Object.entries(invalidCases)) {
  test(`B16, B15: ${name} is invalid, with the message only in the log`, () => {
    const { usage, lines } = project(files());
    assert.deepEqual(usage, empty('invalid', 'graph-invalid'));
    assert.equal(lines.length, 1);
    assert.match(lines[0], /^graph-invalid: \S/);
  });
}

test('ADR 0062: a commit git cannot read is an infrastructure failure, not a status', () => {
  const source = createGraphSource(usageGraphFiles());
  try {
    assert.throws(() => projectSourceUsage({ checkout: source.dir, commit: '0'.repeat(40), consent }),
      (error) => error instanceof InfrastructureError && /unavailable commit/.test(error.message));
  } finally { source.cleanup(); }
});
