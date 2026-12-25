import test from 'node:test';
import assert from 'node:assert/strict';
import { interpretSourceGraph, kitLineCount, loadSourceGraph, pinnedReader } from '../src/c4/graph.mjs';
import { blobId, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const configOf = (files) => JSON.parse(files['ontology.config.json']);

test('a graph interpreted from its statements alone equals the one loaded from the checkout', () => {
  const files = usageGraphFiles({ uncoveredEvidence: true });
  const source = createGraphSource(files);
  try {
    const { files: parsed, ...loaded } = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files), allowUncoveredEvidence: true });
    assert.deepEqual(parsed.map((file) => file.file), ['graph/graph.ttl']);
    const known = new Map(Object.entries(files).map(([path, text]) => [path, { blobId: blobId(text), lineCount: kitLineCount(text) }]));
    const again = interpretSourceGraph({ quads: parsed.flatMap((file) => file.quads), evidenceSelectors: configOf(files).sourceGraph.evidence, fileAt: (path) => known.get(path), allowUncoveredEvidence: true });
    assert.deepEqual(again, loaded);
  } finally { source.cleanup(); }
});

test('interpretation refuses a citation whose file record does not match', () => {
  const files = usageGraphFiles();
  const source = createGraphSource(files);
  try {
    const { files: parsed } = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
    const interpret = (fileAt) => () => interpretSourceGraph({ quads: parsed.flatMap((file) => file.quads), evidenceSelectors: configOf(files).sourceGraph.evidence, fileAt });
    assert.throws(interpret(() => undefined), /evidence path missing/);
    assert.throws(interpret(() => ({ blobId: '0'.repeat(40), lineCount: 99 })), /evidence blob mismatch/);
    assert.throws(interpret((path) => ({ blobId: blobId(files[path]), lineCount: 0 })), /invalid evidence line range/);
  } finally { source.cleanup(); }
});

test('conflicting coverage makes the graph invalid, whether or not uncovered evidence is allowed', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] += ':clash a kit:GraphCoverage ; kit:pathSelector "src/**" ; kit:priority 0 ; kit:status kit:unknown ; kit:reason "clash" .\n';
  const source = createGraphSource(files);
  try {
    for (const allowUncoveredEvidence of [true, false]) {
      assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files), allowUncoveredEvidence }), /conflicting coverage priority/);
    }
  } finally { source.cleanup(); }
});

test('pinnedReader reads each file once and gives its text, blob id and line count', () => {
  const source = createGraphSource({ 'a.txt': 'one\r\ntwo' });
  try {
    const read = pinnedReader(source.dir, source.commit);
    assert.deepEqual(read('a.txt'), { text: 'one\r\ntwo', blobId: blobId('one\r\ntwo'), lineCount: 2 });
    assert.equal(read('a.txt'), read('a.txt'));
    assert.equal(read('absent.txt'), null);
  } finally { source.cleanup(); }
});
