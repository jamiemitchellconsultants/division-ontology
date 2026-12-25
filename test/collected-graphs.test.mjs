import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Parser } from 'n3';
import { InfrastructureError } from '../src/errors.mjs';
import { readCited } from '../src/collected-graph-format.mjs';
import { collectSourceGraph, pageHeader, readBindingEvidence } from '../src/collected-graphs.mjs';
import { G, KIT, blobId, createGraphSource, kitLineCount, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const ID = 'example/booking';
function collect(files, options = {}) {
  const source = createGraphSource(files);
  try { return collectSourceGraph({ id: ID, origin: 'registered', checkout: source.dir, commit: source.commit, ...options }); }
  finally { source.cleanup(); }
}
const lines = (text, start, end) => text.split('\n').slice(start - 1, end).join('\n');
const plain = (quads) => quads.map((item) => JSON.stringify([item.subject.id, item.predicate.id, item.object.id])).sort();

test('B1, B5, Q1: the statements are exactly those of the graph files, without the bundled schema', () => {
  const files = { ...usageGraphFiles(), 'graph/graph-schema.ttl': `<${KIT}GraphNode> <http://www.w3.org/2000/01/rdf-schema#label> "schema" .\n` };
  const { state, statements } = collect(files);
  assert.deepEqual(state, { status: 'available', reason: null });
  assert.deepEqual(plain(statements), plain(new Parser().parse(files['graph/graph.ttl'])));
  assert.ok(statements.some((item) => item.predicate.value === `${KIT}basis` && item.object.value === `${KIT}inferred`), 'inferred stays inferred');
});

test('B2, Q1: every evidence record has its lines exactly as in the file, and the file its blob id', () => {
  const files = usageGraphFiles();
  const { graph, cited } = collect(files);
  const read = readCited(cited);
  assert.equal(read.evidence.size, graph.evidence.size);
  for (const { iri, path, startLine, endLine } of graph.evidence.values()) {
    assert.equal(read.evidence.get(iri).citedText, lines(files[path], startLine, endLine), iri);
    assert.deepEqual(read.files.get(path), { blobId: blobId(files[path]), lineCount: kitLineCount(files[path]), pageHeader: null });
  }
  assert.ok(![...read.evidence.values()].some((entry) => entry.citedText.includes('export function start')), 'an uncited line is not collected');
});

test('B3: evidence outside covered areas is kept, with the area status', () => {
  const read = readCited(collect(usageGraphFiles({ uncoveredEvidence: true })).cited);
  assert.deepEqual(read.evidence.get(`${G}e-vendor`), { citedText: 'export const vendored = true;', coverageStatus: 'excluded' });
  assert.equal(read.evidence.get(`${G}e-api`).coverageStatus, 'covered');
  const narrow = usageGraphFiles();
  narrow['graph/graph.ttl'] = narrow['graph/graph.ttl'].replace('kit:pathSelector "**"', 'kit:pathSelector "docs/**"');
  assert.equal(readCited(collect(narrow).cited).evidence.get(`${G}e-api`).coverageStatus, 'unknown', 'in no area at all');
});

test('B18: a graph that is not enabled, absent or invalid becomes a status, and nothing is collected', () => {
  const files = usageGraphFiles();
  const cases = [
    [{ 'README.md': 'x\n' }, 'unavailable', 'graph-not-enabled', ''],
    [{ 'ontology.config.json': files['ontology.config.json'] }, 'unavailable', 'graph-absent', ''],
    [{ ...files, 'ontology.config.json': '{' }, 'invalid', 'graph-invalid', /^ontology\.config\.json: /],
    [{ ...files, 'graph/graph.ttl': 'not turtle' }, 'invalid', 'graph-invalid', /^invalid Turtle in graph\/graph\.ttl/],
    [{ ...files, 'src/symbols.ts': 'changed\n' }, 'invalid', 'graph-invalid', /^evidence blob mismatch: src\/symbols\.ts on /],
  ];
  for (const [input, status, code, detail] of cases) {
    const log = [];
    const { state, graph, statements, cited } = collect(input, { log: (line) => log.push(line) });
    assert.deepEqual([state.status, state.reason.code, graph, statements, cited], [status, code, null, [], []]);
    if (detail instanceof RegExp) assert.match(state.reason.detail, detail); else assert.equal(state.reason.detail, detail);
    assert.equal(log.length, status === 'invalid' ? 1 : 0);
  }
});

test('B18: a git failure is never a status', () => {
  const source = createGraphSource(usageGraphFiles());
  try { assert.throws(() => collectSourceGraph({ id: ID, origin: 'registered', checkout: source.dir, commit: '0'.repeat(40) }), InfrastructureError); }
  finally { source.cleanup(); }
});

test('B12: a binding\'s lines are collected although no claim cites them, and evidence that does not match is left out', () => {
  const files = usageGraphFiles();
  const evidence = { sourceId: ID, path: 'src/symbols.ts', startLine: 2, endLine: 2, blobId: blobId(files['src/symbols.ts']), reason: 'reviewed' };
  const log = [];
  const bindingEvidence = [evidence, { ...evidence, blobId: '0'.repeat(40) }, { ...evidence, endLine: 9 }, { ...evidence, path: 'absent.ts' }, { ...evidence, path: '../x' }, { ...evidence, sourceId: 'other/source' }];
  const read = readCited(collect(files, { bindingEvidence, log: (line) => log.push(line) }).cited);
  const { sourceId, reason, ...record } = evidence;
  assert.deepEqual(read.bindings, [{ ...record, citedText: 'export function charge() {}' }]);
  assert.equal(log.length, 4);
  const withoutGraph = collect({ 'src/symbols.ts': files['src/symbols.ts'] }, { bindingEvidence: [evidence] });
  assert.equal(withoutGraph.state.status, 'unavailable');
  assert.deepEqual([...readCited(withoutGraph.cited).files.keys()], ['src/symbols.ts']);
});

test('B2: an exported page keeps only its title and address lines, in place', () => {
  assert.equal(pageHeader('p.md', '---\ntitle: T\nspace: S\nconfluence_url: https://c.test/1\n---\nbody\n'), '---\ntitle: T\n\nconfluence_url: https://c.test/1\n---');
  assert.equal(pageHeader('p.MD', '---\r\ntitle: T\r\nspace: S\r\n---\r\nbody'), '---\r\ntitle: T\r\n\n---\r');
  assert.equal(pageHeader('p.md', '---\nspace: S\n---\n'), '---\n\n---', 'a page without a title or address is still a page');
  for (const [path, text] of [['p.txt', '---\ntitle: T\n---\n'], ['p.md', '# T\n'], ['p.md', '---\ntitle: T\n'], ['p.md', '']]) assert.equal(pageHeader(path, text), null);
});

test('a granted source\'s relationship name declaration is kept as text, and a registered one is not', () => {
  const files = { ...usageGraphFiles(), '.division-relationships.json': '{ "schemaVersion": 1 }\n' };
  assert.equal(readCited(collect(files, { origin: 'granted' }).cited).relationshipNames, files['.division-relationships.json']);
  assert.equal(readCited(collect(files).cited).relationshipNames, null);
});

test('bindings that cannot be read are logged and stop nothing', () => {
  const root = mkdtempSync(join(tmpdir(), 'bindings-'));
  try {
    assert.deepEqual(readBindingEvidence(root), []);
    mkdirSync(join(root, 'c4'));
    writeFileSync(join(root, 'c4/bindings.json'), '{');
    const log = [];
    assert.deepEqual(readBindingEvidence(root, (line) => log.push(line)), []);
    assert.match(log[0], /^c4\/bindings\.json: no binding lines collected/);
    writeFileSync(join(root, 'c4/bindings.json'), JSON.stringify({ schemaVersion: 1, bindings: [{ identityEvidence: { sourceId: ID } }] }));
    assert.deepEqual(readBindingEvidence(root), [{ sourceId: ID }]);
  } finally { rmSync(root, { recursive: true, force: true }); }
});
