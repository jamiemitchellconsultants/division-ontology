import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { checkRelationships, formatProblem } from '../src/relationships.mjs';
import { runRelationshipsCheck } from '../src/cli.mjs';

const NS = 'https://example.test/division#';
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `Meaning of ${name} in full.`, impact: 'both', status: 'current', ...extra });
const list = (...relationships) => JSON.stringify({ schemaVersion: 1, relationships }, null, 2) + '\n';
const core = `@prefix : <${NS}> . @prefix owl: <http://www.w3.org/2002/07/owl#> .\n:StaffId a owl:Class .\n`;
const files = (extra = {}) => new Map(Object.entries({ 'division.json': JSON.stringify({ namespace: NS, stewards: ['steward-one'] }), 'core/ontology.ttl': core, 'sources.json': '{"sources":[]}', ...extra }));
const reader = (map) => (path) => map.get(path) ?? null;
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8' }).trim();

function repo(map) {
  const root = mkdtempSync(join(tmpdir(), 'relationships-check-'));
  git(root, 'init', '-q', '-b', 'main');
  for (const [path, content] of map) { mkdirSync(dirname(join(root, path)), { recursive: true }); writeFileSync(join(root, path), content); }
  git(root, 'add', '-A'); git(root, '-c', 'user.name=T', '-c', 'user.email=t@example.invalid', 'commit', '-q', '-m', 'base');
  return root;
}

test('no lists means no problems', () => assert.deepEqual(checkRelationships({ readHead: reader(files()) }), []));

test('head-only checks both lists and their overlap', () => {
  const problems = checkRelationships({ readHead: reader(files({
    'relationships/master-list.json': list(entry('uses'), entry('StaffId')),
    'relationships/test-list.json': list(entry('uses')) })) }).map(formatProblem);
  assert.ok(problems.includes('relationships/master-list.json: StaffId: iri is a core ontology term'), problems);
  assert.ok(problems.includes('relationships/test-list.json: uses: name is also in the real list'), problems);
});

test('with a base reader, deletions are refused in either list (B19, B23)', () => {
  const base = files({ 'relationships/master-list.json': list(entry('uses')), 'relationships/test-list.json': list(entry('example-a')) });
  const head = files({ 'relationships/master-list.json': list(), 'relationships/test-list.json': list() });
  const problems = checkRelationships({ readHead: reader(head), readBase: reader(base) }).map(formatProblem);
  assert.deepEqual(problems.sort(), ['relationships/master-list.json: uses: was deleted; retire it instead', 'relationships/test-list.json: example-a: was deleted; retire it instead']);
});

test('without a base reader, rewriting IRIs is not compared (initialisation, ADR 0055)', () => {
  assert.deepEqual(checkRelationships({ readHead: reader(files({ 'relationships/master-list.json': list(entry('uses')) })) }), []);
});

test('an unusable list reports one problem and does not crash', () => {
  const problems = checkRelationships({ readHead: reader(files({ 'relationships/master-list.json': '{' })), readBase: reader(files({ 'relationships/master-list.json': list(entry('uses')) })) }).map(formatProblem);
  assert.deepEqual(problems, ['relationships/master-list.json: list: is not valid JSON']);
});

test('runRelationshipsCheck reads the working tree and a base ref, and never writes (Q3)', () => {
  const root = repo(files({ 'relationships/master-list.json': list(entry('uses')) }));
  try {
    writeFileSync(join(root, 'relationships/master-list.json'), list());
    const before = git(root, 'status', '--porcelain');
    assert.deepEqual(runRelationshipsCheck({ root }), []);
    assert.deepEqual(runRelationshipsCheck({ root, base: 'main' }).map(formatProblem), ['relationships/master-list.json: uses: was deleted; retire it instead']);
    assert.equal(git(root, 'status', '--porcelain'), before);
    assert.throws(() => runRelationshipsCheck({ root, base: 'no-such-ref' }), /unknown base ref no-such-ref/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('the CLI exits 1 with each problem, or prints ok', () => {
  const root = repo(files({ 'relationships/master-list.json': list(entry('uses', { impact: 'often' })) }));
  try {
    const cli = join(import.meta.dirname, '../src/cli.mjs');
    let failure;
    try { execFileSync('node', [cli, 'relationships', 'check'], { cwd: root, encoding: 'utf8', stdio: 'pipe' }); } catch (error) { failure = error; }
    assert.equal(failure.status, 1);
    assert.match(failure.stderr, /relationships\/master-list\.json: uses: impact must be one of/);
    writeFileSync(join(root, 'relationships/master-list.json'), list(entry('uses')));
    assert.equal(execFileSync('node', [cli, 'relationships', 'check'], { cwd: root, encoding: 'utf8' }).trim(), 'relationships: ok');
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('B6: registered declarations are checked against the core and other sources', () => {
  const sources = JSON.stringify({ sources: [
    { id: 'fixture/a', namespace: 'https://example.test/a#', relationshipNames: [{ division: NS, namespace: 'https://example.test/b#' }] },
    { id: 'fixture/b', namespace: 'https://example.test/b#' }] });
  const problems = checkRelationships({ readHead: reader(files({ 'sources.json': sources })) }).map(formatProblem);
  assert.deepEqual(problems, ["sources.json (fixture/a): relationshipNames 1: namespace must not be another source's namespace"]);
});

test('B6: granted sources in the catalog count as other sources', () => {
  const sources = JSON.stringify({ sources: [{ id: 'fixture/a', namespace: 'https://example.test/a#', relationshipNames: [{ division: NS, namespace: 'https://example.test/g#' }] }] });
  const catalog = JSON.stringify({ sources: [{ id: 'fixture/g', namespace: 'https://example.test/g#', origin: 'granted' }] });
  assert.equal(checkRelationships({ readHead: reader(files({ 'sources.json': sources, 'dist/catalog.json': catalog })) }).length, 1);
});

test('Q1: 1,000 entries and a test list are checked within 30 seconds', () => {
  const many = Array.from({ length: 1000 }, (_, i) => entry(`rel-${i}`, { alternativeIris: [`https://kit.test/#r${i}`] }));
  const started = performance.now();
  const problems = checkRelationships({ readHead: reader(files({ 'relationships/master-list.json': list(...many), 'relationships/test-list.json': list(entry('example-a')) })),
    readBase: reader(files({ 'relationships/master-list.json': list(...many) })) });
  assert.deepEqual(problems, []);
  assert.ok(performance.now() - started < 30000);
});
