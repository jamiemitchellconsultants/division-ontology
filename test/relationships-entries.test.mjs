import test from 'node:test';
import assert from 'node:assert/strict';
import { IMPACTS, STATUSES, formatProblem, parseList, validateList, validateForPackaging } from '../src/relationships.mjs';

const NS = 'https://example.test/division#';
const FILE = 'relationships/master-list.json';
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `A test relationship called ${name} with a real meaning.`, impact: 'both', status: 'current', ...extra });
const list = (...relationships) => ({ schemaVersion: 1, relationships });
const check = (value, coreIris = new Set()) => validateList(value, { file: FILE, namespace: NS, coreIris }).map(formatProblem);
const has = (problems, text) => assert.ok(problems.some((p) => p.includes(text)), `expected "${text}" in ${JSON.stringify(problems)}`);

test('constants match the behaviours', () => {
  assert.deepEqual(IMPACTS, ['subject-to-object', 'object-to-subject', 'both', 'none']);
  assert.deepEqual(STATUSES, ['current', 'retired']);
});

test('a complete list passes', () => assert.deepEqual(check(list(entry('depends-on'), entry('uses', { impact: 'none' }))), []));

test('parseList reports unusable files once', () => {
  assert.match(formatProblem(parseList('{', FILE).problems[0]), /is not valid JSON/);
  assert.match(formatProblem(parseList('[]', FILE).problems[0]), /must be a JSON object/);
  assert.match(formatProblem(parseList('{"schemaVersion":2,"relationships":[]}', FILE).problems[0]), /schemaVersion must be 1/);
  assert.match(formatProblem(parseList('{"schemaVersion":1}', FILE).problems[0]), /relationships must be an array/);
  assert.equal(parseList('{"schemaVersion":1,"relationships":[]}', FILE).problems.length, 0);
});

test('B7: every required field is present and valid', () => {
  for (const field of ['name', 'iri', 'definition', 'impact', 'status']) {
    const bad = entry('depends-on'); delete bad[field];
    has(check(list(bad)), `has no ${field}`);
  }
  has(check(list(entry('depends-on', { impact: 'sometimes' }))), 'impact must be one of');
  has(check(list(entry('depends-on', { status: 'draft' }))), 'status must be current or retired');
  has(check(list(entry('depends-on', { colour: 'red' }))), 'has unknown field colour');
});

test('B8: names follow the identifier rule', () => {
  for (const name of ['1st', '-x', 'has space', 'dot.ted', 'a'.repeat(65)]) has(check(list(entry(name))), 'name must start with a letter');
  assert.deepEqual(check(list(entry('a'.repeat(64)), entry('B_2-c'))), []);
});

test('B9: names and IRIs are unique, under the namespace, and not core terms', () => {
  has(check(list(entry('uses'), entry('Uses'))), 'name duplicates uses ignoring case');
  has(check(list(entry('uses'), { ...entry('other'), iri: NS + 'uses' })), 'iri duplicates uses');
  has(check(list({ ...entry('uses'), iri: 'https://elsewhere.test/#uses' })), 'iri must be under the division namespace');
  has(check(list({ ...entry('uses'), iri: NS + 'used' })), `iri must be ${NS}uses`);
  has(check(list(entry('StaffId')), new Set([NS + 'StaffId'])), 'iri is a core ontology term');
  has(check(list(entry('a', { alternativeIris: ['https://kit.test/#x'] }), entry('b', { alternativeIris: ['https://kit.test/#x'] }))), 'alternative IRI https://kit.test/#x is also on a');
  has(check(list(entry('a', { alternativeIris: [NS + 'b'] }), entry('b'))), 'is under the division namespace');
  has(check(list(entry('a', { alternativeIris: 'https://kit.test/#x' }))), 'alternativeIris must be a list of HTTP IRIs');
});

test('B10: a definition says more than the name', () => {
  has(check(list(entry('depends-on', { definition: 'Depends_On' }))), 'definition must say more than the name');
  has(check(list(entry('depends-on', { definition: '   ' }))), 'has no definition');
  assert.deepEqual(check(list(entry('depends-on', { definition: 'depends on' }))), []);
});

test('B18/B19: retirement fields and replacements', () => {
  const retired = (extra) => entry('old', { status: 'retired', ...extra });
  assert.deepEqual(check(list(entry('new'), retired({ replacedBy: 'new', retirementReason: 'Merged into new.' }))), []);
  assert.deepEqual(check(list(retired({}))), []);
  has(check(list(entry('old', { replacedBy: 'x' }))), 'only a retired entry has replacedBy or retirementReason');
  has(check(list(retired({ replacedBy: 'missing' }))), 'replacement missing is not in the list');
  has(check(list(retired({ replacedBy: 'gone' }), entry('gone', { status: 'retired' }))), 'replacement gone is retired');
});

test('Q4: every list validateList accepts passes the pre-feature reader rules', () => {
  const accepted = list(entry('a', { alternativeIris: ['https://kit.test/#a'] }), entry('b', { status: 'retired' }));
  assert.deepEqual(check(accepted), []);
  const iris = new Set();
  for (const e of accepted.relationships) {
    assert.ok(typeof e.iri === 'string' && e.iri && !iris.has(e.iri)); iris.add(e.iri);
    assert.ok(IMPACTS.includes(e.impact));
  }
});

test('packaging accepts legacy and new lists and rejects unusable ones', () => {
  assert.equal(validateForPackaging(JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'https://kit.test/#contains', impact: 'both' }] })).relationships.length, 1);
  assert.equal(validateForPackaging(JSON.stringify(list(entry('a', { alternativeIris: ['https://kit.test/#a'] })))).relationships.length, 1);
  for (const bad of ['{', JSON.stringify({ schemaVersion: 2, relationships: [] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'sometimes' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none' }, { iri: 'x', impact: 'both' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ impact: 'none' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', name: '1bad' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', status: 'draft' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', alternativeIris: 'y' }] })]) {
    assert.throws(() => validateForPackaging(bad), /^Error: invalid relationship master list$/);
  }
});
