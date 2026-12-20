import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { createHash } from 'node:crypto';
import { createFixtureDivision, coreNamespace } from './fixtures/onboarding/fixture-division.mjs';
import { validateProjection } from '../src/usage-format.mjs';

const usage = (division) => JSON.parse(division.dist('usage.json'));

test('B1: a division with no sources writes a valid, empty projection', async () => {
  const division = createFixtureDivision();
  try {
    await division.run('build');
    const value = usage(division);
    assert.deepEqual(validateProjection(value), []);
    assert.deepEqual(value.sources, []);
    assert.equal(value.division.namespace, coreNamespace);
    assert.equal(value.catalog.sha256, createHash('sha256').update(division.dist('catalog.json')).digest('hex'));
  } finally { division.cleanup(); }
});

test('B5: a registered source is listed with its identity and full commit, not yet published', async () => {
  const division = createFixtureDivision();
  try {
    const { dir, commit } = division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    const [source] = usage(division).sources;
    assert.deepEqual(
      { id: source.id, origin: source.origin, url: source.url, commit: source.commit, stale: source.stale, status: source.status, reason: source.reason },
      { id: 'example/booking', origin: 'registered', url: dir, commit, stale: false, status: 'not-published', reason: 'consent-absent' },
    );
    assert.equal(source.commit, division.catalog().sources[0].commit);
  } finally { division.cleanup(); }
});

test('B5: a granted source is listed with its GitHub URL', async () => {
  const division = createFixtureDivision();
  try {
    const { commit } = division.addSource('example/granted');
    division.grant('example/granted');
    await division.run('build');
    const [source] = usage(division).sources;
    assert.deepEqual({ id: source.id, origin: source.origin, url: source.url, commit: source.commit }, { id: 'example/granted', origin: 'granted', url: 'https://github.com/example/granted', commit });
  } finally { division.cleanup(); }
});

test('B17: two builds of the same inputs write identical bytes', async () => {
  const division = createFixtureDivision();
  try {
    for (const id of ['example/b', 'example/a']) { division.addSource(id); division.register(id); }
    await division.run('build');
    const first = division.dist('usage.json');
    await division.run('build');
    assert.equal(division.dist('usage.json'), first);
    assert.deepEqual(usage(division).sources.map((s) => s.id), ['example/a', 'example/b']);
  } finally { division.cleanup(); }
});

test('B18: check fails and names usage.json when it is stale or missing', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    await division.run('check');
    const path = join(division.root, 'dist/usage.json');
    writeFileSync(path, readFileSync(path, 'utf8').replace('"consent-absent"', '"consent-invalid"'));
    await assert.rejects(division.run('check'), /generated outputs are stale: usage\.json/);
    rmSync(path);
    await assert.rejects(division.run('check'), /generated outputs are stale: usage\.json/);
    await division.run('build');
    await division.run('check');
  } finally { division.cleanup(); }
});

test('Q5: the catalog outputs keep their shape and never mention usage', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    assert.deepEqual(Object.keys(division.catalog()), ['schemaVersion', 'core', 'sources', 'concepts', 'relations', 'rules', 'importStatus', 'links']);
    for (const name of ['catalog.json', 'catalog.md', 'combined.nq']) assert.doesNotMatch(division.dist(name), /usage|publishUsage/i);
  } finally { division.cleanup(); }
});
