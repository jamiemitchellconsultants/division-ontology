import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { gunzipSync } from 'node:zlib';
import { citedExtract } from '../src/c4/extract.mjs';
import { loadSnapshot } from '../src/c4/snapshot.mjs';
import { buildBundle } from '../src/workspace/bundle.mjs';
import { snapshotContent } from './fixtures/before-source-graphs/content.mjs';
import { pinGitEnvironment } from './fixtures/deterministic-git.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { setup } from './fixtures/representative/setup.mjs';
import { blobId, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const ID = 'example/booking', OTHER = 'example/other';
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const read = (bundle, role) => JSON.parse(bundle.blobs.get(bundle.manifest.files.find((file) => file.role === role).sha256));

// Builds and commits a division, deletes every source repository, and gives the commit to the test.
async function published(files, run, { uncommitted = [] } = {}) {
  const division = createFixtureDivision();
  try {
    division.addSource(ID, { namespace: 'https://example.test/example-booking#' }); division.commitSource(ID, files); division.register(ID);
    division.addSource(OTHER); division.register(OTHER);
    await division.run('build', { log: () => {} });
    rmSync(join(division.root, 'sources'), { recursive: true });
    for (const path of uncommitted) rmSync(join(division.root, path));
    git(division.root, 'init', '-q', '-b', 'main');
    git(division.root, 'add', '-A');
    git(division.root, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', 'division');
    await run({ divisionRoot: division.root, catalogCommit: git(division.root, 'rev-parse', 'HEAD') });
  } finally { division.cleanup(); }
}

test('B11, B12: the demo snapshot, built with every source deleted, holds what the earlier release built from checkouts', async () => {
  pinGitEnvironment();
  const before = JSON.parse(gunzipSync(readFileSync(new URL('./fixtures/before-source-graphs/demo.json.gz', import.meta.url))));
  const directory = mkdtempSync(join(tmpdir(), 'snapshot-division-'));
  try {
    const { divisionRoot, commit, checkouts } = await setup(join(directory, 'demo'), { profile: 'demo' });
    for (const checkout of checkouts.values()) rmSync(checkout, { recursive: true });
    const bundle = buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit });
    assert.deepEqual(snapshotContent(bundle), before.snapshot);
    assert.deepEqual([...new Set(bundle.manifest.files.map((file) => file.role))].sort(), ['c4Registry', 'catalog', 'graphEvidence', 'impactInput', 'nquads', 'projection', 'sourceInventory']);
  } finally { rmSync(directory, { recursive: true, force: true }); }
});

test('B12: an extract has the source file\'s lines where they are cited, and nothing elsewhere', async () => {
  const files = usageGraphFiles();
  const cases = {
    'src/orders-api.ts': 'one\r\ntwo\r\nthree\r\nfour\r\n',
    'src/no-final-newline.ts': 'export const one = 1;\nexport const two = 2;',
    'docs/adr/0001-use-postgresql.md': '---\ntitle: "Use PostgreSQL"\nspace: secret\nconfluence_url: https://c.test/1\n---\nbody\nuncited\n',
    'docs/adr/0002-try-a-queue.md': '---\nspace: secret\n---\ncited\nuncited\n',
  };
  let graph = files['graph/graph.ttl'];
  for (const [path, text] of Object.entries(cases)) { graph = graph.replaceAll(blobId(files[path]), blobId(text)); files[path] = text; }
  graph = graph.replace(/(:e-adr-1 [^;]*;[^;]*; kit:startLine )1( ; kit:endLine )3/, '$14$26').replace(/(:e-adr-2 [^;]*;[^;]*; kit:startLine )1( ; kit:endLine )3/, '$14$24');
  await published({ ...files, 'graph/graph.ttl': graph }, (input) => {
    const source = loadSnapshot(input).sources.get(ID), extract = (path) => citedExtract(source, path).toString();
    assert.equal(extract('src/orders-api.ts'), 'one\r\ntwo\r\nthree\r\n\n', 'CRLF is kept, line 4 is empty');
    assert.equal(extract('src/no-final-newline.ts'), '\nexport const two = 2;\n');
    assert.equal(extract('docs/adr/0001-use-postgresql.md'), '---\ntitle: "Use PostgreSQL"\n\nconfluence_url: https://c.test/1\n---\nbody\n\n', 'cited front matter and body');
    assert.equal(extract('docs/adr/0002-try-a-queue.md'), '---\n\n---\ncited\n\n', 'a page without a title or address');
    assert.throws(() => citedExtract(source, 'vendor/lib.ts'), /no lines of vendor\/lib\.ts were collected/);
  });
});

test('B13: a source whose graph is invalid or missing appears as a gap, with its ontology', async () => {
  await published({ ...usageGraphFiles(), 'graph/graph.ttl': 'not turtle' }, (input) => {
    const bundle = buildBundle(input), projection = read(bundle, 'projection');
    assert.deepEqual(bundle.manifest.sources.map((source) => [source.id, source.graphStatus, source.graphSchemaVersion]), [[ID, 'unavailable', null], [OTHER, 'unavailable', null]]);
    assert.deepEqual(projection.gaps.map((gap) => [gap.code, gap.sourceId]), [['graph-unavailable', ID], ['graph-unavailable', OTHER]]);
    assert.match(projection.gaps[0].reason, /^Source graph is invalid: invalid Turtle in graph\/graph\.ttl/);
    assert.equal(projection.gaps[1].reason, 'Source graph not enabled');
    assert.ok(projection.entities.some((entity) => entity.key.sourceId === ID && entity.key.kind === 'concept'));
  });
});

test('B14: evidence outside covered areas no longer stops a snapshot, and its gap says where it is', async () => {
  await published(usageGraphFiles({ uncoveredEvidence: true }), (input) => {
    const projection = read(buildBundle(input), 'projection');
    assert.deepEqual(projection.gaps.filter((gap) => gap.code === 'evidence-uncovered').map(({ sourceId, reason }) => [sourceId, reason]),
      [[ID, 'vendor/lib.ts lines 1-1 are cited from an area marked excluded: third-party code']]);
    assert.ok(projection.edges.some((edge) => edge.key.identifier.endsWith('#a-vendored')), 'the claim itself is published');
  });
});

test('ADR 0067: a division commit from before the feature is refused with what to do', async () => {
  await published(usageGraphFiles(), (input) => assert.throws(() => loadSnapshot(input), /published before source graphs were collected; run the catalog sync/), { uncommitted: ['dist/graphs.nq'] });
});

test('a collected graph edited by hand is refused, naming the source', async () => {
  await published(usageGraphFiles(), ({ divisionRoot, catalogCommit }) => {
    const path = join(divisionRoot, 'dist/graphs.nq');
    writeFileSync(path, readFileSync(path, 'utf8').replaceAll('schemaVersion> "2"', 'schemaVersion> "9"'));
    git(divisionRoot, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qam', 'tamper');
    assert.throws(() => loadSnapshot({ divisionRoot, catalogCommit: git(divisionRoot, 'rev-parse', 'HEAD') }), /example\/booking: collected graph in dist\/graphs\.nq is not valid: invalid graph schema version/);
    assert.ok(loadSnapshot({ divisionRoot, catalogCommit }));
  });
});
