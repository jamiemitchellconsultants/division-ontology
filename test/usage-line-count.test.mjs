import test from 'node:test';
import assert from 'node:assert/strict';
import { loadSourceGraph } from '../src/c4/graph.mjs';
import { createGraphSource, kitLineCount, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const configOf = (files) => JSON.parse(files['ontology.config.json']);

test('kitLineCount follows the Ontology Kit definition', () => {
  assert.equal(kitLineCount(''), 0);
  assert.equal(kitLineCount('a'), 1);
  assert.equal(kitLineCount('a\n'), 1);
  assert.equal(kitLineCount('a\nb'), 2);
  assert.equal(kitLineCount('\n\n'), 2);
});

test('B6: the loaded graph carries the line count of every evidence file at the commit', () => {
  const files = usageGraphFiles();
  const source = createGraphSource(files);
  try {
    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
    assert.equal(graph.status, 'available');
    assert.ok(graph.evidence.size > 0);
    for (const entry of graph.evidence.values()) assert.equal(graph.lineCounts.get(entry.path), kitLineCount(files[entry.path]), entry.path);
    assert.equal(graph.lineCounts.get('src/no-final-newline.ts'), 2, 'a file without a final newline counts its last line');
    assert.ok([...graph.evidence.values()].every((entry) => !('lineCount' in entry)), 'evidence entries, which the impact engine reads, are unchanged');
  } finally { source.cleanup(); }
});

test('Q1: a graph file larger than 1 MiB loads', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] = `# ${'x'.repeat(2 * 1024 * 1024)}\n${files['graph/graph.ttl']}`;
  const source = createGraphSource(files);
  try {
    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
    assert.equal(graph.status, 'available');
  } finally { source.cleanup(); }
});
