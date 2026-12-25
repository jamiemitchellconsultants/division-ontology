import test from 'node:test';
import assert from 'node:assert/strict';
import { appendFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import oxigraph from 'oxigraph';
import { readCited } from '../src/collected-graph-format.mjs';
import { collectSourceGraph } from '../src/collected-graphs.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { G, blobId, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const NAMESPACE = 'https://example.test/example-booking#';
const quiet = { log: () => {} };
function collect(files, options = {}) {
  const source = createGraphSource(files);
  try { return collectSourceGraph({ id: 'example/booking', origin: 'registered', namespace: NAMESPACE, checkout: source.dir, commit: source.commit, ...options }); }
  finally { source.cleanup(); }
}
const withTurtle = (turtle, files = usageGraphFiles()) => ({ ...files, 'graph/extra.ttl': `${turtle}\n` });
const sparqlTool = (text) => { const store = new oxigraph.Store(); store.load(text, { format: 'application/n-quads' }); return store.size; };

async function withDivision(run) {
  const division = createFixtureDivision();
  try {
    for (const id of ['example/booking', 'example/other']) { division.addSource(id); division.commitSource(id, usageGraphFiles()); }
    division.register('example/booking'); division.grant('example/other');
    await run(division, (id) => division.catalog().sources.find((source) => source.id === id));
  } finally { division.cleanup(); }
}

test('relative addresses are resolved against the source namespace, as in its ontology, and the division keeps building', () => withDivision(async (division, source) => {
  division.commitSource('example/other', withTurtle('<> <http://www.w3.org/2000/01/rdf-schema#label> "Graph" . <#t> <https://p.test/p> <#u> .'));
  for (const command of ['build', 'build', 'check']) await division.run(command, quiet);
  assert.equal(source('example/other').graph.status, 'available');
  const text = division.dist('graphs.nq');
  assert.match(text, /^<https:\/\/example\.test\/example-other> <http:\/\/www\.w3\.org\/2000\/01\/rdf-schema#label> "Graph"/m);
  assert.match(text, /<https:\/\/example\.test\/example-other#t> <https:\/\/p\.test\/p> <https:\/\/example\.test\/example-other#u>/);
  assert.ok(sparqlTool(text) > 0);
}));

test('B18: a graph that no SPARQL tool could load is invalid on its own, and names the file and the problem', () => withDivision(async (division, source) => {
  for (const turtle of ['<http://e.test/%zz> <https://p.test/p> "x" .', '<http://e.test/a[b]> <https://p.test/p> "x" .', '<http://e.test:port/> <https://p.test/p> "x" .', '<http://[::zz]/> <https://p.test/p> "x" .', '<http://e.test/\ufffe> <https://p.test/p> "x" .', '<http://e.test/a#b#c> <https://p.test/p> "x" .',
    '<https://s.test/s> <https://p.test/p> "x"^^<http://e.test/%zz> .', '<https://s.test/s> <https://p.test/p> "x"@abcdefghijk .']) {
    division.commitSource('example/other', withTurtle(turtle));
    for (const command of ['build', 'check']) await division.run(command, quiet);
    assert.equal(source('example/other').graph.reason?.code, 'graph-invalid', turtle);
    assert.match(source('example/other').graph.reason.detail, /graph\/extra\.ttl: /, turtle);
    assert.equal(source('example/booking').graph.status, 'available');
    assert.ok(sparqlTool(division.dist('graphs.nq')) > 0);
  }
  division.commitSource('example/other', { 'graph/extra.ttl': null });
  await division.run('build', quiet);
  assert.equal(source('example/other').graph.status, 'available', 'fixing the source is enough');
}));

test('unusual but valid addresses are kept, and a SPARQL tool accepts them', () => withDivision(async (division, source) => {
  division.commitSource('example/other', withTurtle(['http://[2001:db8::1]:8080/a', 'https://user:pw@e.test:443/', 'https://e.test/?\ue000', 'urn:isbn:0451450523', 'mailto:a@b.test', 'https://e.test/caf\u00e9?q=1&r=%C3%A9#frag', 'tag:e.test,2026:x', "https://e.test/a'(b)*;,=~!$"]
    .map((iri) => `<${iri}> <https://p.test/p> "x"@en-GB .`).join('\n')));
  await division.run('build', quiet);
  assert.deepEqual(source('example/other').graph, { status: 'available', reason: null });
  assert.ok(sparqlTool(division.dist('graphs.nq')) > 0);
}));

test('an RDF 1.2 triple term is refused, because its blank nodes cannot be labelled repeatably', () => {
  const { state } = collect(withTurtle('<https://s.test/s> <https://p.test/p> <<( <https://a.test/a> <https://b.test/b> <https://c.test/c> )>> .'));
  assert.equal(state.reason?.code, 'graph-invalid');
  assert.match(state.reason.detail, /^graph\/extra\.ttl: .*triple term/);
});

test('B1, Q1: file names with accents, spaces and quotes lose nothing', () => {
  const plain = collect(usageGraphFiles());
  for (const name of ['caf\u00e9.ts', 'ends with space ', 'a "quoted" name.ts']) {
    const files = usageGraphFiles(), path = `src/${name}`;
    files[path] = files['src/symbols.ts'];
    files['graph/graph.ttl'] = files['graph/graph.ttl'].replace('"src/symbols.ts"', JSON.stringify(path));
    const { state, cited } = collect(files);
    assert.deepEqual(state, { status: 'available', reason: null }, name);
    assert.equal(readCited(cited).files.get(path)?.blobId, blobId(files[path]), name);
    const extra = { ...usageGraphFiles(), [`graph/${name.replace('.ts', '').trim()}.ttl`]: '<https://s.test/s> <https://p.test/p> "extra" .\n' };
    assert.equal(collect(extra).statements.length, plain.statements.length + 1, `graph file ${name}`);
  }
});

test('B18: a path that looks like a git pattern is a content problem, not a build failure', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] = files['graph/graph.ttl'].replace('"src/symbols.ts"', '":(glob)src/symbols.ts"');
  assert.match(collect(files).state.reason.detail, /^evidence path missing/);
  const config = JSON.parse(files['ontology.config.json']); config.sourceGraph.root = ':(glob)graph';
  assert.equal(collect({ ...usageGraphFiles(), 'ontology.config.json': JSON.stringify(config) }).state.reason.code, 'graph-absent');
});

test('B18: the published reason says which citation is wrong', () => {
  const reason = (change) => { const files = usageGraphFiles(); change(files); return collect(files).state.reason?.detail; };
  assert.equal(reason((files) => { files['src/symbols.ts'] = 'changed\n'; }), `evidence blob mismatch: src/symbols.ts on ${G}e-symbols`);
  assert.equal(reason((files) => { delete files['src/symbols.ts']; }), `evidence path missing: src/symbols.ts on ${G}e-symbols`);
  assert.equal(reason((files) => { files['graph/graph.ttl'] = files['graph/graph.ttl'].replace('"src/symbols.ts" ; kit:startLine 1 ; kit:endLine 1', '"src/symbols.ts" ; kit:startLine 1 ; kit:endLine 9'); }), `invalid evidence line range: src/symbols.ts lines 1-9 on ${G}e-symbols`);
  const latin1 = Buffer.from('caf\u00e9\n', 'latin1');
  assert.equal(reason((files) => {
    files['graph/graph.ttl'] = files['graph/graph.ttl'].replace(blobId(files['src/symbols.ts']), createHash('sha1').update(`blob ${latin1.length}\0`).update(latin1).digest('hex'));
    files['src/symbols.ts'] = latin1;
  }), `evidence file is not UTF-8 text: src/symbols.ts on ${G}e-symbols`);
});

test('a damaged dist/graphs.nq says how to recover', () => withDivision(async (division) => {
  await division.run('build', quiet);
  appendFileSync(join(division.root, 'dist/graphs.nq'), '<> <not n-quads\n');
  await assert.rejects(division.run('build', quiet), /dist\/graphs\.nq cannot be read: .*restore dist\/ from the last good commit/);
}));
