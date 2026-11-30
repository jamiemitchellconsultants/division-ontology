import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { buildImpactBundle } from '../../src/c4/impact-bundle.mjs';
import { loadMasterList } from '../../src/c4/master-list.mjs';
import { loadRegistries } from '../../src/c4/registry.mjs';
import { loadSnapshot } from '../../src/c4/snapshot.mjs';
import { hash, jsonBytes, pinnedBytes, writeBundle } from '../../src/workspace/bundle.mjs';
import { pinGitEnvironment } from '../../test/fixtures/deterministic-git.mjs';
import { withPilotFixture } from '../../test/fixtures/c4/fixture-repos.mjs';
import { withConfluenceFixture } from '../../test/fixtures/impact/confluence-repos.mjs';
import { withMeaningFixture } from '../../test/fixtures/impact/meaning-repos.mjs';
import { withPagingFixture } from '../../test/fixtures/impact/paging-repos.mjs';

function packaged(bundle, manifest) {
  const manifestBytes = jsonBytes(manifest);
  return { ...bundle, manifest, manifestBytes, id: hash(manifestBytes) };
}

// The corpus tests impact directly. Add the required workspace roles so the
// publisher can stage the same impact input on a deployed stack.
function workspaceBundle(fixture, catalogCommit = fixture.catalogCommit) {
  const { divisionRoot, registryCommit } = fixture;
  const snapshot = loadSnapshot({ ...fixture, catalogCommit });
  const registry = loadRegistries({ divisionRoot, registryCommit, snapshot });
  const masterList = loadMasterList({ divisionRoot, catalogCommit });
  const catalogBytes = pinnedBytes(divisionRoot, catalogCommit, 'dist/catalog.json');
  const bundle = buildImpactBundle({ snapshot, registry, masterList, catalogBytes });
  const files = [...bundle.manifest.files];
  const add = (role, path, bytes) => {
    const sha256 = hash(bytes);
    bundle.blobs.set(sha256, bytes);
    files.push({ role, sourceId: 'division-core', path, sha256, bytes: bytes.length });
  };
  add('catalog', 'dist/catalog.json', catalogBytes);
  add('nquads', 'dist/combined.nq', Buffer.alloc(0));
  add('sourceInventory', 'sources.json', pinnedBytes(divisionRoot, catalogCommit, 'sources.json'));
  add('projection', 'projection.json', jsonBytes({ entities: [], relationshipTypes: [], edges: [], gaps: [] }));
  return packaged(bundle, { ...bundle.manifest, files });
}

export async function preparePagingImpactFixture(directory, options = {}) {
  pinGitEnvironment();
  let prepared;
  await withPagingFixture(fixture => {
    let bundle = workspaceBundle(fixture);
    if (options.pageEvidence) {
      const files = bundle.manifest.files.filter(file =>
        file.role !== 'graphEvidence' || file.path !== 'pages/late-page.md');
      assert.equal(files.length, bundle.manifest.files.length - 1, 'Omit exactly the later page body.');
      bundle = packaged(bundle, { ...bundle.manifest, files });
    }
    writeBundle(bundle, directory);
    prepared = { directory, id: bundle.id, manifest: bundle.manifest };
  }, options);
  return prepared;
}

export async function prepareCrossingImpactFixture(directory, specialized) {
  pinGitEnvironment();
  let prepared;
  await withMeaningFixture(fixture => {
    const bundle = workspaceBundle(fixture, specialized ? fixture.specializedCommit : fixture.catalogCommit);
    writeBundle(bundle, directory);
    prepared = { directory, id: bundle.id, manifest: bundle.manifest };
  });
  return prepared;
}

export async function prepareImpactFixtures(output, referenceDirectory) {
  pinGitEnvironment();
  const fixtures = {};
  const save = (name, bundle) => {
    const directory = join(output, name);
    writeBundle(bundle, directory);
    fixtures[name] = { directory, id: bundle.id, manifest: bundle.manifest };
  };
  await withConfluenceFixture(fixture => {
    const bundle = workspaceBundle(fixture);
    save('confluence', bundle);
    const files = bundle.manifest.files.filter(file =>
      file.role !== 'graphEvidence' || file.path !== 'pages/expense-policy.md');
    assert.equal(files.length, bundle.manifest.files.length - 1, 'the missing-text fixture omits only the expense page');
    save('missingText', packaged(bundle, { ...bundle.manifest, files }));
  });
  await withMeaningFixture(fixture => {
    save('meaning', workspaceBundle(fixture));
    save('unlinked', workspaceBundle(fixture, fixture.unlinkedCommit));
    save('specialized', workspaceBundle(fixture, fixture.specializedCommit));
  });
  fixtures.paging = await preparePagingImpactFixture(join(output, 'paging'));
  await withPilotFixture(fixture => save('pilot', workspaceBundle(fixture)));

  const manifests = readdirSync(join(referenceDirectory, 'manifests'));
  assert.equal(manifests.length, 1, 'supply one exported reference fixture');
  assert.match(manifests[0], /^[a-f0-9]{64}\.json$/);
  const id = manifests[0].slice(0, -5);
  const manifestBytes = readFileSync(join(referenceDirectory, 'manifests', manifests[0]));
  const manifest = JSON.parse(manifestBytes);
  assert.equal(hash(manifestBytes), id);
  assert.deepEqual(manifest.sources.map(source => source.id), ['fixture/large']);
  const input = manifest.files.find(file => file.role === 'impactInput');
  assert.ok(input, 'reference fixture has an impact model');
  const bytes = readFileSync(join(referenceDirectory, 'blobs', input.sha256));
  assert.equal(hash(bytes), input.sha256);
  const graph = JSON.parse(bytes).sources[0].graph;
  assert.equal(graph.nodes.length, 10_000);
  assert.equal(graph.assertions.length, 50_000);
  fixtures.reference = { directory: referenceDirectory, id, manifest };
  return fixtures;
}
