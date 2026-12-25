import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { runCli } from '../src/cli.mjs';
import { verifyRefresh } from '../src/verify-refresh.mjs';
import { buildBundle } from '../src/workspace/bundle.mjs';
import { coreNamespace, createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const REGISTERED = 'example/booking', GRANTED = 'example/granted';
const quiet = { log: () => {} };
const FILES = ['combined.nq', 'graphs.nq'];

async function withRetired(run) {
  const division = createFixtureDivision();
  try {
    for (const id of [REGISTERED, GRANTED]) {
      division.addSource(id, { terms: ['StaffId'] });
      division.commitSource(id, { ...usageGraphFiles(), '.division-usage.json': '{"schemaVersion":1,"publishUsage":true}' });
    }
    mkdirSync(join(division.root, 'links'), { recursive: true });
    writeFileSync(join(division.root, 'links/booking.json'), JSON.stringify({ source: REGISTERED, links: [{ local: 'https://example.test/example-booking#StaffId', shared: `${coreNamespace}StaffId`, relation: 'exact' }] }));
    division.register(REGISTERED, { publishUsage: true, linksPath: 'links/booking.json' });
    division.grant(GRANTED);
    await division.run('build', quiet);
    await run(division);
  } finally { division.cleanup(); }
}
const source = (division, id) => division.catalog().sources.find((item) => item.id === id);
const usage = (division, id) => JSON.parse(division.dist('usage.json')).sources.find((item) => item.id === id);

test('B15: retired sources are never read, and their ontology, graph, links and usage stay as they were', () => withRetired(async (division) => {
  const before = Object.fromEntries(FILES.map((name) => [name, division.dist(name)]));
  const links = division.catalog().links, used = [REGISTERED, GRANTED].map((id) => usage(division, id)), commits = [REGISTERED, GRANTED].map((id) => source(division, id).commit);
  assert.equal(links.length, 1);
  assert.ok(used.every((entry) => entry.records.length > 0));
  for (const id of [REGISTERED, GRANTED]) { division.retire(id); division.deleteSource(id); }
  division.revoke(GRANTED);
  await division.run('build', quiet);
  for (const name of FILES) assert.equal(division.dist(name), before[name], name);
  assert.deepEqual(division.catalog().links, links);
  assert.deepEqual([REGISTERED, GRANTED].map((id) => usage(division, id)), used);
  assert.deepEqual([REGISTERED, GRANTED].map((id) => [source(division, id).retired, source(division, id).stale, source(division, id).commit, source(division, id).graph.status]), commits.map((commit) => [true, false, commit, 'available']));
  assert.deepEqual(division.catalog().importStatus, [{ source: GRANTED, status: 'retired', attemptedCommit: null, publishedCommit: commits[1] }]);
  assert.match(division.dist('catalog.md'), new RegExp(`${REGISTERED} \\| \`${commits[0]}\` \\| 1 \\| retired \\| available \\|`));
  await division.run('check', quiet);
}));

test('B15: a retired source that still changes and is still granted is not read', () => withRetired(async (division) => {
  const { commit } = source(division, GRANTED);
  division.retire(GRANTED);
  division.commitSource(GRANTED, { 'docs/ontology.ttl': 'not turtle' });
  await division.run('build', quiet);
  assert.deepEqual([source(division, GRANTED).commit, source(division, GRANTED).retired], [commit, true]);
}));

test('B15: un-retiring a source imports it like any other', () => withRetired(async (division) => {
  for (const id of [REGISTERED, GRANTED]) { division.retire(id); }
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) { division.unretire(id); division.commitSource(id, { 'src/new.ts': 'x\n' }); }
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) assert.deepEqual([source(division, id).commit, source(division, id).retired], [division.head(id), false]);
}));

test('B15: a division whose only granted source is retired builds without the source-read App', () => withRetired(async (division) => {
  division.retire(GRANTED);
  await runCli(['build', '--checkout', `${REGISTERED}=${division.urlFor(REGISTERED)}`], { root: division.root, grantProvider: null, ...quiet });
  assert.equal(source(division, GRANTED).retired, true);
}));

test('B15: a retired id that has nothing published, is repeated or lost its entry stops the build', () => withRetired(async (division) => {
  const manifest = JSON.parse(readFileSync(join(division.root, 'sources.json'), 'utf8'));
  const cases = [
    [{ ...manifest, retired: ['example/never'] }, /example\/never: a source with no published version cannot be retired/],
    [{ ...manifest, retired: [GRANTED, GRANTED] }, /duplicate retired source example\/granted/],
    [{ ...manifest, retired: GRANTED }, /retired must be a list of owner\/name ids/],
    [{ sources: [], retired: [REGISTERED] }, /example\/booking: a retired registered source keeps its sources\.json entry/],
  ];
  for (const [value, error] of cases) {
    writeFileSync(join(division.root, 'sources.json'), JSON.stringify(value));
    await assert.rejects(runCli(['build'], { root: division.root, grantProvider: division.provider, urlFor: division.urlFor, ...quiet }), error);
  }
}));

test('a steward can still withdraw a retired registered source\'s usage consent', () => withRetired(async (division) => {
  division.retire(REGISTERED);
  division.register(REGISTERED, { linksPath: 'links/booking.json' });
  await division.run('build', quiet);
  assert.deepEqual([usage(division, REGISTERED).status, usage(division, REGISTERED).records], ['not-published', []]);
}));

test('B10, B15: retiring needs a steward, and the catalog change that follows does not', () => withRetired(async (division) => {
  const decide = (changedPaths, classification) => evaluateMergePolicy({ changedPaths, classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed;
  assert.equal(decide(['sources.json'], { mode: 'review', reasons: [] }), false);
  division.retire(REGISTERED); division.deleteSource(REGISTERED);
  const candidate = division.cloneRoot();
  await division.run('build', { root: candidate, ...quiet });
  const changedPaths = ['dist/catalog.json', 'dist/catalog.md', 'dist/usage.json'];
  const classification = await verifyRefresh({ baseRoot: division.root, candidateDist: join(candidate, 'dist'), changedPaths, grantProvider: division.provider, urlFor: division.urlFor });
  assert.equal(classification.mode, 'automatic');
  assert.equal(decide(changedPaths, classification), true);
}));

test('B15: the workspace shows a retired source, at its last commit, as a gap', () => withRetired(async (division) => {
  division.retire(REGISTERED); division.deleteSource(REGISTERED);
  await division.run('build', quiet);
  const git = (...args) => execFileSync('git', args, { cwd: division.root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
  git('init', '-q', '-b', 'main'); git('add', 'dist', 'sources.json', 'division.json');
  git('-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', 'division');
  const bundle = buildBundle({ divisionRoot: division.root, catalogCommit: git('rev-parse', 'HEAD') });
  const { gaps } = JSON.parse(bundle.blobs.get(bundle.manifest.files.find((file) => file.role === 'projection').sha256));
  assert.deepEqual(gaps.filter((gap) => gap.code === 'source-retired'), [{ code: 'source-retired', sourceId: REGISTERED, reason: `Source is retired; its data is as last imported at commit ${source(division, REGISTERED).commit}` }]);
  assert.equal(bundle.manifest.sources.find((item) => item.id === REGISTERED).graphStatus, 'available');
}));
