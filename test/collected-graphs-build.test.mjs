import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { gunzipSync } from 'node:zlib';
import { Parser } from 'n3';
import { InfrastructureError } from '../src/errors.mjs';
import { collectedStatements, parseGraphs, readCited } from '../src/collected-graph-format.mjs';
import { pinGitEnvironment } from './fixtures/deterministic-git.mjs';
import { publishedUsage } from './fixtures/before-source-graphs/content.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { setup } from './fixtures/representative/setup.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const REGISTERED = 'example/booking', GRANTED = 'example/granted';
const quiet = { log: () => {} };
const broken = { 'graph/graph.ttl': 'not turtle' };
async function withDivision(run) {
  const division = createFixtureDivision();
  try {
    division.addSource(REGISTERED); division.commitSource(REGISTERED, usageGraphFiles()); division.register(REGISTERED);
    division.addSource(GRANTED); division.commitSource(GRANTED, usageGraphFiles()); division.grant(GRANTED);
    await run(division);
  } finally { division.cleanup(); }
}
const source = (division, id) => division.catalog().sources.find((item) => item.id === id);
const collected = (division, id, commit = source(division, id).commit) => collectedStatements(parseGraphs(division.dist('graphs.nq')), id, commit);

test('B1, B4, B19: registered and granted graphs are collected at the catalog commit, each in its own named graphs', () => withDivision(async (division) => {
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) {
    assert.deepEqual([source(division, id).graph, source(division, id).retired], [{ status: 'available', reason: null }, false]);
    assert.equal(source(division, id).commit, division.head(id));
    assert.equal(readCited(collected(division, id).cited).evidence.size, 6);
  }
  assert.equal(parseGraphs(division.dist('graphs.nq')).size, 4);
  assert.match(division.dist('catalog.md'), new RegExp(`\\| ${GRANTED} \\| \`[0-9a-f]{40}\` \\| 1 \\| current \\| available \\|`));
}));

test('B5: a denotation creates no link, equivalence or shared term', () => withDivision(async (division) => {
  await division.run('build', quiet);
  assert.deepEqual(division.catalog().links, []);
  const graphs = new Set(new Parser({ format: 'N-Quads' }).parse(division.dist('combined.nq')).map((item) => item.graph.value.split(':').slice(0, 3).join(':')));
  assert.deepEqual([...graphs].sort(), ['urn:division-ontology:core', 'urn:division-ontology:source']);
  assert.ok(collected(division, REGISTERED).statements.some((item) => item.predicate.value.endsWith('#denotes')));
}));

test('B9: a second build changes nothing, and check names a stale or missing graphs.nq', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const first = division.dist('graphs.nq'), path = join(division.root, 'dist/graphs.nq');
  await division.run('build', quiet);
  assert.equal(division.dist('graphs.nq'), first);
  await division.run('check', quiet);
  writeFileSync(path, `${first}\n`);
  await assert.rejects(division.run('check', quiet), /generated outputs are stale: graphs\.nq/);
  rmSync(path);
  await assert.rejects(division.run('check', quiet), /graphs\.nq/);
}));

test('B18, B19: a broken graph is shown as invalid and blocks nothing, and comes back when fixed', () => withDivision(async (division) => {
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) {
    division.commitSource(id, broken);
    await division.run('build', quiet);
    assert.equal(source(division, id).commit, division.head(id), 'the ontology is imported at the new commit');
    assert.deepEqual([source(division, id).graph.status, source(division, id).graph.reason.code], ['invalid', 'graph-invalid']);
    assert.equal(collected(division, id), null, 'no earlier graph stands in');
    assert.match(division.dist('catalog.md'), new RegExp(`${id} .*\\| current \\| invalid: graph-invalid: invalid Turtle in graph/graph\\.ttl`));
    division.commitSource(id, usageGraphFiles());
    await division.run('build', quiet);
    assert.equal(source(division, id).graph.status, 'available');
  }
}));

test('B18: a source with no graph is listed with its reason', () => withDivision(async (division) => {
  division.commitSource(REGISTERED, { 'ontology.config.json': null });
  await division.run('build', quiet);
  assert.deepEqual(source(division, REGISTERED).graph, { status: 'unavailable', reason: { code: 'graph-not-enabled', detail: '' } });
  assert.match(division.dist('catalog.md'), /unavailable: graph-not-enabled \|/);
}));

test('B18: a git failure stops the build and leaves the published files alone', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const before = ['catalog.json', 'graphs.nq'].map((name) => division.dist(name));
  division.commitSource(REGISTERED, { 'src/new.ts': 'x\n' });
  process.env.DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB = 'none';
  try { await assert.rejects(division.run('build', quiet), InfrastructureError); } finally { delete process.env.DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB; }
  assert.deepEqual(['catalog.json', 'graphs.nq'].map((name) => division.dist(name)), before);
}));

test('B17: a stale source keeps its graph and cited text, after a failed import and after access is removed', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const { commit } = source(division, GRANTED), before = division.dist('graphs.nq');
  division.commitSource(GRANTED, { 'docs/ontology.ttl': 'not turtle' });
  for (const change of [() => {}, () => division.revoke(GRANTED)]) {
    change();
    await division.run('build', quiet);
    assert.deepEqual([source(division, GRANTED).stale, source(division, GRANTED).commit, source(division, GRANTED).graph.status], [true, commit, 'available']);
    assert.equal(division.dist('graphs.nq'), before);
    await division.run('check', quiet);
  }
  assert.match(division.dist('catalog.md'), new RegExp(`${GRANTED} .*\\| stale \\| available \\|`));
}));

test('B17: a stale source last published before this feature is listed as not collected', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const catalog = division.catalog();
  for (const item of catalog.sources) { delete item.graph; delete item.retired; }
  writeFileSync(join(division.root, 'dist/catalog.json'), JSON.stringify(catalog));
  rmSync(join(division.root, 'dist/graphs.nq'));
  division.revoke(GRANTED);
  await division.run('build', quiet);
  assert.equal(source(division, GRANTED).graph.reason.code, 'graph-not-collected');
  assert.equal(source(division, REGISTERED).graph.status, 'available');
}));

test('B17: a published graph missing from the committed file fails the build', () => withDivision(async (division) => {
  await division.run('build', quiet);
  rmSync(join(division.root, 'dist/graphs.nq'));
  await assert.rejects(division.run('build', quiet), /example\/granted: published source graph is missing from dist\/graphs\.nq/);
}));

test('Q3: combined.nq and the usage records are what the release before this feature published', async () => {
  pinGitEnvironment();
  const before = JSON.parse(gunzipSync(readFileSync(new URL('./fixtures/before-source-graphs/demo.json.gz', import.meta.url))));
  const directory = mkdtempSync(join(tmpdir(), 'collected-q3-'));
  try {
    const { divisionRoot, checkouts } = await setup(join(directory, 'demo'), { profile: 'demo' });
    assert.equal(createHash('sha256').update(readFileSync(join(divisionRoot, 'dist/combined.nq'))).digest('hex'), before.combinedSha256);
    assert.deepEqual(await publishedUsage({ divisionRoot, checkouts }), before.usage);
  } finally { rmSync(directory, { recursive: true, force: true }); }
});
