import test from 'node:test';
import assert from 'node:assert/strict';
import { checkOverlap, compareLists, formatProblem } from '../src/relationships.mjs';

const NS = 'https://example.test/division#';
const FILE = 'relationships/master-list.json';
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `Meaning of ${name} in full.`, impact: 'both', status: 'current', ...extra });
const list = (...relationships) => ({ schemaVersion: 1, relationships });
const diff = (base, head) => compareLists(base, head, FILE).map(formatProblem);
const has = (problems, text) => assert.ok(problems.some((p) => p.includes(text)), `expected "${text}" in ${JSON.stringify(problems)}`);

test('B11: definition wording, added alternatives, retiring and new entries pass', () => {
  const base = list(entry('uses', { alternativeIris: ['https://kit.test/#uses'] }), entry('owns'));
  const head = list(
    entry('uses', { definition: 'Clearer wording of uses.', alternativeIris: ['https://kit.test/#uses', 'https://kit.test/#use'] }),
    entry('owns', { status: 'retired', replacedBy: 'governs', retirementReason: 'Folded into governs.' }),
    entry('governs'));
  assert.deepEqual(diff(base, head), []);
});

test('B11: name, IRI and direction never change in place', () => {
  has(diff(list(entry('uses')), list(entry('uses', { impact: 'none' }))), 'uses: impact cannot change');
  has(diff(list(entry('uses')), list({ ...entry('uses'), iri: NS + 'uses2' })), 'uses: iri cannot change');
  has(diff(list(entry('uses')), list({ ...entry('used'), iri: NS + 'uses' })), 'uses: name cannot change');
  has(diff(list(entry('uses', { alternativeIris: ['https://kit.test/#u'] })), list(entry('uses'))), 'alternative IRI https://kit.test/#u cannot be removed');
});

test('B11: a retired entry never becomes current again', () => {
  has(diff(list(entry('old', { status: 'retired' })), list(entry('old'))), 'old: a retired entry cannot become current again');
});

test('B18: retiring keeps the definition unchanged', () => {
  has(diff(list(entry('uses')), list(entry('uses', { status: 'retired', definition: 'Changed while retiring.' }))), 'uses: definition cannot change while the entry is retired');
});

test('B19: deleting an entry is refused, retired or not', () => {
  has(diff(list(entry('uses'), entry('owns')), list(entry('uses'))), 'owns: was deleted; retire it instead');
  has(diff(list(entry('old', { status: 'retired' })), list()), 'old: was deleted; retire it instead');
});

test('B21/B23: the test list may not share a name or IRI with the real list', () => {
  const real = list(entry('uses', { alternativeIris: ['https://kit.test/#u'] }));
  assert.deepEqual(checkOverlap(real, list(entry('example-forward'))), []);
  const problems = checkOverlap(real, list(entry('Uses'), { ...entry('example-x'), iri: NS + 'uses' }, entry('example-y', { alternativeIris: ['https://kit.test/#u'] }))).map(formatProblem);
  has(problems, 'relationships/test-list.json: Uses: name is also in the real list');
  has(problems, `IRI ${NS}uses is also in the real list`);
  has(problems, 'IRI https://kit.test/#u is also in the real list');
});
