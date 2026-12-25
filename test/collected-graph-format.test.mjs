import test from 'node:test';
import assert from 'node:assert/strict';
import { Parser } from 'n3';
import { TERM, citedStatements, collectedStatements, graphNames, labelBlankNodes, parseGraphs, readCited, renderGraphs } from '../src/collected-graph-format.mjs';

const COMMIT = 'a'.repeat(40);
const parse = (text) => new Parser().parse(`@prefix : <https://example.test/#> . ${text}`);
const text = (quads) => quads.map((item) => `${item.subject.id} ${item.predicate.id} ${item.object.id}`).sort();
const cited = {
  evidenceSelectors: { implementation: ['src/**'], 'selected-document': ['docs/**'] },
  relationshipNames: '{\n  "schemaVersion": 1\n}\n',
  files: new Map([['docs/page é.md', { blobId: 'b'.repeat(40), lineCount: 7, pageHeader: '---\r\ntitle: "A \\"page\\""\r\n\r\n---' }], ['src/a.ts', { blobId: 'c'.repeat(40), lineCount: 3, pageHeader: null }]]),
  evidence: new Map([['https://example.test/#e', { citedText: 'one\r\n\ttwo "quoted" \\ \u2028 é 😀', coverageStatus: 'excluded' }]]),
  bindings: [{ path: 'src/a.ts', startLine: 2, endLine: 3, blobId: 'c'.repeat(40), citedText: 'x\ny' }],
};

test('graph names carry the source and the commit', () => {
  assert.deepEqual(graphNames('owner/name', COMMIT), {
    statements: `urn:division-ontology:source-graph:owner%2Fname:${COMMIT}`,
    cited: `urn:division-ontology:cited:owner%2Fname:${COMMIT}`,
  });
});

test('B2: what the division adds survives being written and read, byte for byte', async () => {
  const file = await renderGraphs([{ id: 'owner/name', commit: COMMIT, statements: [], cited: citedStatements('owner/name', cited) }]);
  const read = collectedStatements(parseGraphs(file), 'owner/name', COMMIT);
  assert.deepEqual(readCited(read.cited), cited);
  assert.ok(read.cited.every((item) => item.predicate.value.startsWith(TERM)), 'B4: every added statement uses a division term');
});

test('B9: blank nodes get repeatable labels that differ between files and sources', async () => {
  const quads = () => parse(':a :p [ :q "1" ] . :b :p [ :q "1" ] .');
  const first = labelBlankNodes(quads(), 'owner/one', 'graph/a.ttl');
  assert.deepEqual(text(first), text(labelBlankNodes(quads(), 'owner/one', 'graph/a.ttl')));
  const labels = (items) => new Set(items.flatMap((item) => [item.subject, item.object]).filter((item) => item.termType === 'BlankNode').map((item) => item.value));
  assert.equal(labels(first).size, 2);
  for (const other of [['owner/one', 'graph/b.ttl'], ['owner/two', 'graph/a.ttl']]) {
    assert.deepEqual([...labels(labelBlankNodes(quads(), ...other))].filter((label) => labels(first).has(label)), []);
  }
});

test('B9: order of entries and statements does not change the bytes, and carrying a source keeps them', async () => {
  const one = { id: 'owner/one', commit: COMMIT, statements: labelBlankNodes(parse(':a :p [ :q "1" ], "x" .'), 'owner/one', 'g.ttl'), cited: citedStatements('owner/one', cited) };
  const two = { id: 'owner/two', commit: COMMIT, statements: parse(':a :p "y" .'), cited: [] };
  const file = await renderGraphs([one, two]);
  assert.equal(await renderGraphs([two, { ...one, statements: [...one.statements].reverse(), cited: [...one.cited].reverse() }]), file);
  const graphs = parseGraphs(file);
  const carried = ['owner/one', 'owner/two'].map((id) => ({ id, commit: COMMIT, ...collectedStatements(graphs, id, COMMIT) }));
  assert.equal(await renderGraphs(carried), file);
});

test('an empty division writes an empty file, and an uncollected source reads as null', async () => {
  assert.equal(await renderGraphs([]), '');
  assert.equal(collectedStatements(parseGraphs(''), 'owner/name', COMMIT), null);
});
