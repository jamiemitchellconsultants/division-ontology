import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { GRAPH_REASONS, TERM, citedStatements } from '../src/collected-graph-format.mjs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

test('B8: the guide names every named graph, division term, status and reason', () => {
  const guide = read('docs/source-graphs.md');
  const cited = { evidenceSelectors: {}, relationshipNames: '', files: new Map([['a.md', { blobId: '', lineCount: 1, pageHeader: '' }]]), evidence: new Map([['urn:e', { citedText: '', coverageStatus: '' }]]), bindings: [{ path: 'a.md', startLine: 1, endLine: 1, blobId: '', citedText: '' }] };
  const terms = new Set(citedStatements('owner/name', cited).map((item) => item.predicate.value.slice(TERM.length)));
  assert.equal(terms.size, 10);
  for (const name of [...terms, 'available', ...Object.keys(GRAPH_REASONS), ...Object.values(GRAPH_REASONS).flat()]) assert.ok(guide.includes(`\`${name}\``), name);
  for (const graph of ['core', 'links', 'source:<source>:<commit>', 'source-graph:<source>:<commit>', 'cited:<source>:<commit>']) assert.ok(guide.includes(`\`urn:division-ontology:${graph}\``), graph);
});

test('B8, B15: the steward and agent documents lead to the guide and say what registering publishes', () => {
  for (const path of ['README.md', 'GOVERNANCE.md']) assert.match(read(path), /docs\/source-graphs\.md/, path);
  assert.match(read('docs/agents-start-here.md'), /source-graphs\.md/);
  assert.match(read('GOVERNANCE.md'), /## Retired sources[\s\S]*steward approval/);
  for (const path of ['AGENTS.md', 'GOVERNANCE.md', 'README.md']) assert.match(read(path), /knowledge graph[\s\S]{0,30}lines that graph cites/, path);
});

test('B11: the README no longer asks for source checkouts to publish or to run the C4 commands', () => {
  const readme = read('README.md');
  assert.doesNotMatch(readme, /--division-root <dir> --checkout/);
  assert.doesNotMatch(readme, /npm run c4 .*--checkout/);
});
