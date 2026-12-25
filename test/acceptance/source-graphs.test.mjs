// Feature #478 acceptance: one check per behaviour (B1–B19) and per quality attribute (Q1–Q3), driven through what a
// steward, a skilled reader and a workspace deployer use: the build, check, bundle and C4 commands as separate processes,
// the files in dist/, a standard SPARQL engine, and the published guide. Sources are real git repositories, read here with
// git and n3 alone, so a comparison never relies on the code it checks.
import test, { after, before } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gunzipSync } from 'node:zlib';
import { evaluateMergePolicy } from '../../src/merge-policy.mjs';
import { verifyRefresh } from '../../src/verify-refresh.mjs';
import { publishedUsage, snapshotContent } from '../fixtures/before-source-graphs/content.mjs';
import { pinGitEnvironment } from '../fixtures/deterministic-git.mjs';
import { createFixtureDivision } from '../fixtures/onboarding/fixture-division.mjs';
import { setup } from '../fixtures/representative/setup.mjs';
import { blobId, usageGraphFiles } from '../fixtures/usage/source-graph.mjs';
import { KIT, ask, checkAcrossSources, checkNothingLost, checkOneSource, lines, queriesIn, readOriginal } from './source-graphs-answers.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));
const REG = 'example/booking', GRANTED = 'example/granted';
const quiet = { log: () => {} };
const guide = readFileSync(join(repoRoot, 'docs/source-graphs.md'), 'utf8');
const queries = queriesIn(guide);
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'] });
const sha256 = (bytes) => createHash('sha256').update(bytes).digest('hex');

pinGitEnvironment();
// Git refuses every transport and any proxy-aware client fails, so a command that reached for a source would fail (Q2).
const offline = { ...process.env, GIT_ALLOW_PROTOCOL: 'none', HTTPS_PROXY: 'http://127.0.0.1:9', HTTP_PROXY: 'http://127.0.0.1:9', DIVISION_SOURCE_APP: 'disabled' };
function run(script, args, cwd) {
  const result = spawnSync(process.execPath, [join(repoRoot, script), ...args], { cwd, encoding: 'utf8', env: offline, maxBuffer: 1 << 28 });
  return { code: result.status, out: result.stdout, err: result.stderr };
}
function ok(result) { assert.equal(result.code, 0, result.err || result.out); return result; }
const flags = (checkouts) => [...checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
const commitAll = (root, message) => { git(root, 'add', '-A'); git(root, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', message); return git(root, 'rev-parse', 'HEAD').trim(); };

const catalogOf = (root) => JSON.parse(readFileSync(join(root, 'dist/catalog.json'), 'utf8'));
const sourceIn = (catalog, id) => catalog.sources.find((source) => source.id === id);

function bundleOf(root, commit, extra = []) {
  const output = join(mkdtempSync(join(tmpdir(), 'source-graphs-bundle-')), 'bundle');
  const id = ok(run('src/workspace/bundle-cli.mjs', ['--catalog-commit', commit, '--output', output, ...extra], root)).out.trim();
  const manifest = JSON.parse(readFileSync(join(output, 'manifests', `${id}.json`), 'utf8'));
  const blobs = new Map(readdirSync(join(output, 'blobs')).map((name) => [name, readFileSync(join(output, 'blobs', name))]));
  rmSync(join(output, '..'), { recursive: true });
  const read = (role) => JSON.parse(blobs.get(manifest.files.find((file) => file.role === role).sha256));
  return { id, manifest, blobs, projection: read('projection') };
}

// The linked division: Ecommerce, Warehouse and Accounting, with nodes that denote each source's Order and two reviewed links.
let area, linked, original, originals;
before(async () => {
  area = mkdtempSync(join(tmpdir(), 'source-graphs-acceptance-'));
  linked = await setup(join(area, 'linked'), { profile: 'linked' });
  original = new Map([...linked.checkouts].map(([id, checkout]) => [id, readOriginal(checkout)]));
  originals = new Map([...original].map(([id, value]) => [id.split('/')[1], value]));
});
after(() => rmSync(area, { recursive: true, force: true }));

/** A copy of the linked division, committed, with none of its sources reachable from it. */
function cloneLinked() {
  const root = mkdtempSync(join(tmpdir(), 'source-graphs-clone-'));
  git(root, 'clone', '-q', linked.divisionRoot, 'division');
  return { root: join(root, 'division'), remove: () => rmSync(root, { recursive: true, force: true }) };
}
async function withDivision(sources, check) {
  const division = createFixtureDivision();
  try {
    for (const [id, files, how] of sources) {
      division.addSource(id); division.commitSource(id, files);
      if (how === 'granted') division.grant(id); else division.register(id, how);
    }
    await division.run('build', quiet);
    await check(division, (id) => sourceIn(division.catalog(), id));
  } finally { division.cleanup(); }
}
const commitDivision = (division) => { if (!existsSync(join(division.root, '.git'))) git(division.root, 'init', '-q', '-b', 'main'); writeFileSync(join(division.root, '.gitignore'), 'sources/\n'); return commitAll(division.root, 'division'); };

// ---------- Outcome 1: the built repository holds everything a source's graph says ----------

test('B1: the graph is imported with the ontology, at the same commit and with no extra setting', () => {
  const catalog = catalogOf(linked.divisionRoot);
  assert.doesNotMatch(readFileSync(join(linked.divisionRoot, 'sources.json'), 'utf8'), /graph/i, 'no setting mentions graphs');
  for (const [id, { commit, quads }] of original) {
    assert.equal(sourceIn(catalog, id).commit, commit);
    const [{ count }] = ask(linked.divisionRoot, `SELECT (COUNT(*) AS ?count) WHERE { GRAPH <urn:division-ontology:source-graph:${encodeURIComponent(id)}:${commit}> { ?s ?p ?o } }`);
    assert.equal(Number(count), new Set(quads.map((item) => JSON.stringify([item.subject.id, item.predicate.id, item.object.id]))).size, id);
  }
  const inferred = ask(linked.divisionRoot, `SELECT ?a WHERE { GRAPH ?g { ?a <${KIT}basis> <${KIT}inferred> } }`);
  assert.equal(inferred.length, [...original.values()].flatMap(({ quads }) => quads).filter((item) => item.object.value === `${KIT}inferred`).length);
});

test('B2: every citation can be read, with its path, lines and blob id, and nothing else of the file is there', async () => {
  const rows = ask(linked.divisionRoot, `PREFIX kit: <${KIT}> PREFIX d: <urn:division-ontology:term:>
    SELECT ?e ?path ?start ?end ?blob ?text WHERE { GRAPH ?g { ?e kit:path ?path ; kit:startLine ?start ; kit:endLine ?end ; kit:blobId ?blob } GRAPH ?c { ?e d:citedText ?text } }`);
  const all = [...original.values()].flatMap(({ evidence, show, checkout, commit }) => evidence.map((item) => ({ ...item, show, checkout, commit })));
  assert.equal(rows.length, all.length);
  for (const item of all) {
    const row = rows.find((candidate) => candidate.e === item.iri);
    assert.equal(row.text, lines(item.show(item.path), item.start, item.end), item.iri);
    assert.equal(row.blob, git(item.checkout, 'rev-parse', `${item.commit}:${item.path}`).trim());
  }
  const page = '---\ntitle: Claims policy\nspace: PRIVATE-SPACE\nconfluence_url: https://confluence.example.test/1\n---\nCited line.\nUNCITED-LINE\n';
  const files = usageGraphFiles();
  files['graph/graph.ttl'] = files['graph/graph.ttl'].replaceAll(blobId(files['docs/adr/0001-use-postgresql.md']), blobId(page)).replace(/(:e-adr-1 [^;]*;[^;]*; kit:startLine )1( ; kit:endLine )3/, '$16$26');
  files['docs/adr/0001-use-postgresql.md'] = page;
  await withDivision([[REG, files, {}]], (division) => {
    const text = division.dist('graphs.nq');
    for (const kept of ['title: Claims policy', 'confluence_url: https://confluence.example.test/1', 'Cited line.']) assert.ok(text.includes(kept), kept);
    for (const left of ['PRIVATE-SPACE', 'UNCITED-LINE']) assert.ok(!text.includes(left), left);
  });
});

test('B3: evidence outside covered areas is kept, and a query can tell it apart', async () => {
  const files = usageGraphFiles({ uncoveredEvidence: true });
  await withDivision([[REG, files, {}]], (division) => {
    const status = (path) => ask(division.root, `SELECT ?status ?text WHERE { GRAPH ?g { ?e <${KIT}path> "${path}" } GRAPH ?c { ?e <urn:division-ontology:term:coverageStatus> ?status ; <urn:division-ontology:term:citedText> ?text } }`);
    assert.deepEqual(status('vendor/lib.ts'), [{ status: 'excluded', text: 'export const vendored = true;' }]);
    assert.ok(status('src/orders-api.ts').every((row) => row.status === 'covered'));
    assert.equal(ask(division.root, `SELECT ?a WHERE { GRAPH ?g { ?a <${KIT}evidence> ?e . ?e <${KIT}path> "vendor/lib.ts" . ?a a <${KIT}GraphAssertion> } }`).length, 2, 'the claims it supports are kept');
  });
});

test('B4: every statement says where it came from, and ontology queries return what they did before', () => {
  const kinds = new Set(ask(linked.divisionRoot, 'SELECT DISTINCT ?g WHERE { GRAPH ?g { ?s ?p ?o } }').map((row) => row.g.split(':').slice(0, 3).join(':')));
  assert.deepEqual([...kinds].sort(), ['cited', 'core', 'links', 'source', 'source-graph'].map((kind) => `urn:division-ontology:${kind}`));
  for (const [id, { commit }] of original) for (const kind of ['source', 'source-graph', 'cited']) {
    assert.equal(ask(linked.divisionRoot, `ASK { GRAPH <urn:division-ontology:${kind}:${encodeURIComponent(id)}:${commit}> { ?s ?p ?o } }`.replace('ASK', 'SELECT ?s WHERE').replace(/ }$/, ' } LIMIT 1')).length, 1, `${id} ${kind}`);
  }
  const terms = 'SELECT ?term WHERE { GRAPH ?g { ?term a <http://www.w3.org/2002/07/owl#Class> } }';
  assert.deepEqual(ask(linked.divisionRoot, terms).map((row) => row.term).sort(), ask(linked.divisionRoot, terms, ['combined.nq']).map((row) => row.term).sort());
});

test('B5: a denotation or an equal label creates no link, equivalence or shared term', () => {
  const catalog = catalogOf(linked.divisionRoot);
  assert.deepEqual(catalog.links.map((link) => link.source).sort(), ['fixture/ecommerce', 'fixture/warehouse'], 'only the reviewed links');
  assert.deepEqual(catalog.concepts.filter((concept) => concept.source === 'division-core').map((concept) => concept.label), ['BusinessOrder']);
  assert.equal(ask(linked.divisionRoot, `SELECT ?n WHERE { GRAPH ?g { ?n <${KIT}denotes> ?t } }`).length, 3, 'all three denotations are published as claims');
  assert.equal(ask(linked.divisionRoot, 'SELECT ?s WHERE { GRAPH ?g { ?s <http://www.w3.org/2002/07/owl#equivalentClass> ?o } }').length, 0);
});

// ---------- Outcome 2: questions can be answered from a clone alone ----------

const answers = (root) => queries.map((query) => ask(root, query));
test('B6: questions about one source are answered from a clone', () => { const clone = cloneLinked(); try { checkOneSource(answers(clone.root)); } finally { clone.remove(); } });

test('B7: questions across sources are answered through reviewed links, and Accounting is absent', () => { const clone = cloneLinked(); try { checkAcrossSources(answers(clone.root), originals); } finally { clone.remove(); } });

test('B8: the guide says where everything is and gives the six queries ready to run', () => {
  assert.equal(queries.length, 6);
  for (const word of ['dist/graphs.nq', 'dist/combined.nq', 'dist/catalog.json', 'citedText', 'coverageStatus', 'available', 'unavailable', 'invalid', 'source-graph', 'cited']) assert.ok(guide.includes(word), word);
  assert.match(readFileSync(join(repoRoot, 'README.md'), 'utf8'), /docs\/source-graphs\.md/);
});

test('B9: the build repeats byte for byte, and the check names a stale copy', () => {
  const clone = cloneLinked();
  try {
    const path = join(clone.root, 'dist/graphs.nq'), first = readFileSync(path);
    ok(run('src/cli.mjs', ['build', ...flags([...linked.checkouts].reverse())], clone.root));
    assert.ok(readFileSync(path).equals(first), 'another folder and another order give the same bytes');
    ok(run('src/cli.mjs', ['check', ...flags(linked.checkouts)], clone.root));
    writeFileSync(path, first.subarray(0, first.length - 20));
    const stale = run('src/cli.mjs', ['check', ...flags(linked.checkouts)], clone.root);
    assert.equal(stale.code, 1);
    assert.match(stale.err, /generated outputs are stale: .*graphs\.nq/);
  } finally { clone.remove(); }
});

test('B10: a graph change merges automatically once a fresh build matches it, and a tampered one is refused', () => withDivision([[REG, usageGraphFiles(), {}]], async (division) => {
  division.commitSource(REG, { 'graph/graph.ttl': usageGraphFiles()['graph/graph.ttl'].replace('rdfs:label "pg"', 'rdfs:label "PostgreSQL"') });
  const candidate = division.cloneRoot();
  await division.run('build', { root: candidate, ...quiet });
  const changedPaths = ['dist/catalog.json', 'dist/catalog.md', 'dist/graphs.nq', 'dist/usage.json'];
  const verify = () => verifyRefresh({ baseRoot: division.root, candidateDist: join(candidate, 'dist'), changedPaths, checkoutOverrides: division.overrides(), grantProvider: division.provider, urlFor: division.urlFor });
  const classification = await verify();
  assert.equal(classification.mode, 'automatic');
  assert.equal(evaluateMergePolicy({ changedPaths, classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed, true);
  writeFileSync(join(candidate, 'dist/graphs.nq'), '');
  await assert.rejects(verify(), /graphs\.nq does not match a fresh build/);
}));

// ---------- Outcome 3: the workspace deploys from the built repository alone ----------

test('B11: a snapshot is built from a clone alone, and the publish command asks for no checkout', () => {
  const clone = cloneLinked();
  try {
    const { manifest } = bundleOf(clone.root, linked.commit, ['--registry-commit', linked.commit]);
    assert.ok(manifest.sources.every((source) => source.graphStatus === 'available'));
    assert.match(run('src/workspace/publish.mjs', ['--division-root', clone.root, '--checkout', 'a/b=/c'], clone.root).err, /unknown or repeated argument --checkout/);
  } finally { clone.remove(); }
});

test('B12: the workspace and the C4 commands show what the release before this feature showed', async () => {
  const recorded = JSON.parse(gunzipSync(readFileSync(join(repoRoot, 'test/fixtures/before-source-graphs/demo.json.gz'))));
  const demo = await setup(join(area, 'demo'), { profile: 'demo' });
  for (const checkout of demo.checkouts.values()) rmSync(checkout, { recursive: true });
  assert.deepEqual(snapshotContent(bundleOf(demo.divisionRoot, demo.commit, ['--registry-commit', demo.commit])), recorded.snapshot);
  const output = join(area, 'c4');
  ok(run('src/c4/cli.mjs', ['view', '--catalog-commit', demo.commit, '--registry-commit', demo.commit, '--output', output, '--level', 'context', '--focus', 'fixture/ecommerce=https://example.test/ecommerce/graph#system'], demo.divisionRoot));
  const view = JSON.parse(readFileSync(join(output, 'view-context.json'), 'utf8'));
  assert.ok(view.items.length > 1 && !view.gaps.some((gap) => gap.code === 'stale-binding'), 'bindings hold without a checkout');
});

test('B13: a source without a graph appears as a gap, with its ontology', () => withDivision([[REG, { ...usageGraphFiles(), 'graph/graph.ttl': 'not turtle' }, {}], [GRANTED, usageGraphFiles(), 'granted']], (division) => {
  const { manifest, projection } = bundleOf(division.root, commitDivision(division));
  assert.deepEqual(manifest.sources.map((source) => [source.id, source.graphStatus]), [[REG, 'unavailable'], [GRANTED, 'available']]);
  assert.match(projection.gaps.find((gap) => gap.sourceId === REG).reason, /^Source graph is invalid: /);
  assert.ok(projection.entities.some((entity) => entity.key.sourceId === REG && entity.key.kind === 'concept'));
}));

test('B14: evidence outside covered areas is a gap and does not stop the snapshot', () => withDivision([[REG, usageGraphFiles({ uncoveredEvidence: true }), {}]], (division) => {
  const { manifest, projection } = bundleOf(division.root, commitDivision(division));
  assert.equal(manifest.sources[0].graphStatus, 'available');
  assert.deepEqual(projection.gaps.filter((gap) => gap.code === 'evidence-uncovered').map((gap) => gap.reason), ['vendor/lib.ts lines 1-1 are cited from an area marked excluded: third-party code']);
  assert.ok(projection.edges.some((edge) => edge.key.identifier.endsWith('#a-vendored')));
}));

// ---------- Outcome 4: knowledge outlasts its source ----------

test('B15: a steward retires a registered and a granted source, readable or not, and can bring them back', () => withDivision([[REG, usageGraphFiles(), { publishUsage: true }], [GRANTED, { ...usageGraphFiles(), '.division-usage.json': '{"schemaVersion":1,"publishUsage":true}' }, 'granted']], async (division, source) => {
  const kept = ['combined.nq', 'graphs.nq'].map((name) => division.dist(name)), usage = JSON.parse(division.dist('usage.json')).sources, commits = [REG, GRANTED].map((id) => source(id).commit);
  assert.equal(evaluateMergePolicy({ changedPaths: ['sources.json'], classification: { mode: 'review', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed, false, 'retiring needs a steward');
  division.retire(REG); division.retire(GRANTED);
  division.commitSource(GRANTED, { 'docs/ontology.ttl': 'not turtle' });
  const away = mkdtempSync(join(tmpdir(), 'source-graphs-away-'));
  cpSync(division.urlFor(REG), join(away, 'reg'), { recursive: true });
  division.deleteSource(REG);
  try {
    for (const command of ['build', 'check']) await division.run(command, quiet);
    assert.deepEqual(['combined.nq', 'graphs.nq'].map((name) => division.dist(name)), kept);
    assert.deepEqual(JSON.parse(division.dist('usage.json')).sources, usage);
    assert.deepEqual([REG, GRANTED].map((id) => [source(id).retired, source(id).commit]), commits.map((commit) => [true, commit]));
    assert.equal(division.dist('catalog.md').match(/\| retired \| available \|/g).length, 2);
    const { projection } = bundleOf(division.root, commitDivision(division));
    const shown = new Map(projection.gaps.filter((gap) => gap.code === 'source-retired').map((gap) => [gap.sourceId, gap.reason]));
    assert.deepEqual([REG, GRANTED].map((id) => shown.get(id)), commits.map((commit) => `Source is retired; its data is as last imported at commit ${commit}`));
    mkdirSync(join(division.urlFor(REG), '..'), { recursive: true });
    cpSync(join(away, 'reg'), division.urlFor(REG), { recursive: true });
    division.unretire(REG);
    division.commitSource(REG, { 'src/later.ts': 'export {};\n' });
    await division.run('build', quiet);
    assert.deepEqual([source(REG).retired, source(REG).commit], [false, division.head(REG)]);
  } finally { rmSync(away, { recursive: true }); }
}));

test('B16: after Warehouse is retired and deleted, the build passes, the answers are the same and a snapshot builds', () => {
  const clone = cloneLinked();
  try {
    const previous = answers(clone.root), manifest = join(clone.root, 'sources.json');
    writeFileSync(manifest, JSON.stringify({ ...JSON.parse(readFileSync(manifest, 'utf8')), retired: ['fixture/warehouse'] }));
    const others = new Map([...linked.checkouts].filter(([id]) => id !== 'fixture/warehouse'));
    for (const command of ['build', 'check']) ok(run('src/cli.mjs', [command, ...flags(others)], clone.root));
    assert.deepEqual(answers(clone.root), previous);
    checkOneSource(previous); checkAcrossSources(previous, originals);
    const commit = commitAll(clone.root, 'Retire Warehouse');
    const { manifest: snapshot } = bundleOf(clone.root, commit, ['--registry-commit', commit]);
    assert.ok(snapshot.sources.every((source) => source.graphStatus === 'available'));
  } finally { clone.remove(); }
});

test('B17: a stale source keeps its graph and cited text at its last published commit', () => withDivision([[GRANTED, usageGraphFiles(), 'granted']], async (division, source) => {
  const { commit } = source(GRANTED), graphs = division.dist('graphs.nq');
  division.commitSource(GRANTED, { 'docs/ontology.ttl': 'not turtle' });
  for (const change of [() => {}, () => division.revoke(GRANTED)]) {
    change();
    for (const command of ['build', 'check']) await division.run(command, quiet);
    assert.deepEqual([source(GRANTED).stale, source(GRANTED).commit, source(GRANTED).graph.status], [true, commit, 'available']);
    assert.equal(division.dist('graphs.nq'), graphs);
  }
}));

// ---------- Outcome 5: a graph problem stays contained and visible ----------

const faults = [
  ['is not enabled', { 'ontology.config.json': '{"sourceGraph":{"enabled":false}}' }, 'unavailable', 'graph-not-enabled'],
  ['is absent', { 'graph/graph.ttl': null }, 'unavailable', 'graph-absent'],
  ['is not Turtle', { 'graph/graph.ttl': 'not turtle' }, 'invalid', 'graph-invalid'],
  ['cites a file that changed', { 'src/symbols.ts': 'changed\n' }, 'invalid', 'graph-invalid'],
  ['has an address no tool can read', { 'graph/extra.ttl': '<http://e.test/%zz> <https://p.test/p> "x" .\n' }, 'invalid', 'graph-invalid'],
];
test('B18: a missing or broken graph never blocks an ontology or another source, and comes back when fixed', () => withDivision([[REG, usageGraphFiles(), {}], [GRANTED, usageGraphFiles(), 'granted']], async (division, source) => {
  for (const [name, change, status, code] of faults) {
    division.commitSource(REG, change);
    await division.run('build', quiet);
    assert.deepEqual([source(REG).commit, source(REG).graph.status, source(REG).graph.reason.code], [division.head(REG), status, code], name);
    assert.equal(source(GRANTED).graph.status, 'available', name);
    assert.equal(ask(division.root, 'SELECT DISTINCT ?g WHERE { GRAPH ?g { ?s ?p ?o } }', ['graphs.nq']).filter((row) => row.g.includes('booking')).length, 0, `${name}: no earlier graph stands in`);
    division.commitSource(REG, { ...usageGraphFiles(), 'graph/extra.ttl': null });
    await division.run('build', quiet);
    assert.equal(source(REG).graph.status, 'available', name);
  }
}));

test('B18: a failure to read git stops the build and leaves the published files as they were', () => {
  const clone = cloneLinked();
  try {
    const published = readFileSync(join(clone.root, 'dist/graphs.nq'));
    const failed = run('src/cli.mjs', ['build'], clone.root);
    assert.equal(failed.code, 1);
    assert.ok(readFileSync(join(clone.root, 'dist/graphs.nq')).equals(published));
  } finally { clone.remove(); }
});

test('B19: every source shows its graph status, and why it has none, in both forms of the catalog', () => withDivision([[REG, { ...usageGraphFiles(), 'graph/graph.ttl': 'not turtle' }, {}], ['example/plain', { 'README.md': 'x\n' }, {}], [GRANTED, usageGraphFiles(), 'granted']], (division, source) => {
  const readable = division.dist('catalog.md');
  for (const [id, status, reason] of [[REG, 'invalid', /graph-invalid: invalid Turtle in graph\/graph\.ttl/], ['example/plain', 'unavailable', /graph-not-enabled/], [GRANTED, 'available', null]]) {
    assert.equal(source(id).graph.status, status);
    const row = readable.split('\n').find((line) => line.startsWith(`| ${id} |`));
    assert.ok(row.includes(`| ${status}`), row);
    if (reason) { assert.match(row, reason); assert.ok(source(id).graph.reason.code); } else assert.equal(source(id).graph.reason, null);
  }
}));

// ---------- Quality attributes ----------

test('Q1: nothing is lost: every statement and every cited line of every source matches', () => {
  let statements = 0, records = 0;
  for (const [id, source] of original) {
    const found = checkNothingLost(linked.divisionRoot, id, source);
    statements += found.statements; records += found.citations;
  }
  assert.ok(statements > 1000 && records > 100, `${statements} statements, ${records} citations`);
});

test('Q2: the environment used above really has no way to reach a source', () => {
  const attempt = spawnSync('git', ['ls-remote', 'https://github.com/jamiemitchellconsultants/division-ontology.git'], { env: offline, encoding: 'utf8' });
  assert.notEqual(attempt.status, 0);
  assert.match(attempt.stderr, /not allowed/);
  const clone = cloneLinked();
  try { assert.match(run('src/cli.mjs', ['build'], clone.root).err, /clone|not allowed/i, 'a build without checkouts fails instead of finding another way'); } finally { clone.remove(); }
});

test('Q3: ontology statements, links and usage records are what the release before this feature published', async () => {
  const recorded = JSON.parse(gunzipSync(readFileSync(join(repoRoot, 'test/fixtures/before-source-graphs/demo.json.gz'))));
  const demo = await setup(join(area, 'demo-q3'), { profile: 'demo' });
  assert.equal(sha256(readFileSync(join(demo.divisionRoot, 'dist/combined.nq'))), recorded.combinedSha256);
  assert.deepEqual(await publishedUsage(demo), recorded.usage);
});
