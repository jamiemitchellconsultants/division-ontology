import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { GENERATED_FILES, GENERATED_PATHS } from '../src/output.mjs';
import { classifyRefresh } from '../src/refresh-policy.mjs';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { changedDistPaths, prepareRefreshBody, renderRefreshBody, usageChanges } from '../src/refresh-body.mjs';

const catalog = { schemaVersion: 1, core: { namespace: 'https://example.test/division#', version: '1', conceptCount: 0 }, sources: [], concepts: [], relations: [], rules: [], importStatus: [], links: [] };
const projection = (sources) => JSON.stringify({ sources });
const source = (id, status, records = 0, stale = false) => ({ id, status, stale, records: Array.from({ length: records }, () => ({})) });
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });

test('dist/usage.json is one of the generated files', () => {
  assert.deepEqual(GENERATED_FILES, ['catalog.json', 'catalog.md', 'combined.nq', 'graphs.nq', 'usage.json']);
  assert.ok(GENERATED_PATHS.includes('dist/usage.json'));
});

test('B21: a refresh that changes only dist/usage.json is automatic', () => {
  const result = classifyRefresh({ previousCatalog: catalog, nextCatalog: catalog, previousNQuads: '', nextNQuads: '', changedPaths: ['dist/usage.json'] });
  assert.deepEqual(result, { mode: 'automatic', reasons: [] });
  const merge = evaluateMergePolicy({ changedPaths: ['dist/usage.json', 'dist/catalog.json'], classification: result, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(merge.allowed, true);
});

test('B21: dist/usage.json cannot share a pull request with authored files', () => {
  const merge = evaluateMergePolicy({ changedPaths: ['dist/usage.json', 'README.md'], classification: { mode: 'automatic', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(merge.allowed, false);
  assert.match(merge.reason, /separate pull requests/);
});

test('usageChanges lists sources whose status or record count changed', () => {
  const before = projection([source('o/a', 'not-published'), source('o/b', 'available', 2), source('o/gone', 'available', 1)]);
  const after = projection([source('o/a', 'available', 3), source('o/b', 'available', 2), source('o/new', 'invalid'), source('o/z', 'available', 1, true)]);
  assert.deepEqual(usageChanges(before, after), [
    { id: 'o/a', before: 'not-published (0)', after: 'available (3)' },
    { id: 'o/gone', before: 'available (1)', after: '—' },
    { id: 'o/new', before: '—', after: 'invalid (0)' },
    { id: 'o/z', before: '—', after: 'available, stale (1)' },
  ]);
  assert.deepEqual(usageChanges(null, projection([])), []);
});

test('the refresh body shows usage changes', () => {
  const body = renderRefreshBody({ catalog: { sources: [] }, mode: 'automatic', reasons: [], fingerprint: '0'.repeat(12), usageChanges: [{ id: 'o/a', before: '—', after: 'available (3)' }] });
  assert.match(body, /### Usage\n\n\| Source \| Before \(records\) \| After \(records\) \|/);
  assert.match(body, /\| o\/a \| — \| available \(3\) \|/);
  assert.doesNotMatch(renderRefreshBody({ catalog: { sources: [] }, mode: 'automatic', reasons: [], fingerprint: '0'.repeat(12) }), /### Usage/);
});

test('the first, untracked dist/usage.json is proposed by the sync', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    const root = division.root;
    git(root, 'init', '-q', '-b', 'main');
    git(root, 'add', '--', 'core', 'links', 'division.json', 'sources.json', 'dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq');
    git(root, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '-m', 'before the feature');
    assert.deepEqual(changedDistPaths(root), ['dist/graphs.nq', 'dist/usage.json']);
    const bodyPath = join(root, '..', `${root.split('/').pop()}-body.md`);
    assert.equal(prepareRefreshBody(root, bodyPath), 'automatic');
    const body = readFileSync(bodyPath, 'utf8');
    assert.match(body, /\| example\/booking \| — \| not-published \(0\) \|/);
    execFileSync('rm', ['-f', bodyPath]);
  } finally { division.cleanup(); }
});

test('B24: nothing copies the projection out of the division repository', () => {
  const pages = readFileSync('.github/workflows/pages.yml', 'utf8');
  assert.deepEqual([...pages.matchAll(/^\s+path: (.+)$/gm)].map((m) => m[1].trim()), ['site']);
  const files = (dir) => readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? files(join(dir, e.name)) : [join(dir, e.name)]));
  for (const file of [...files('src/workspace'), ...files('site'), ...files('.github/workflows')]) {
    assert.doesNotMatch(readFileSync(file, 'utf8'), /usage\.json/, `${file} must not read or copy dist/usage.json`);
  }
});
