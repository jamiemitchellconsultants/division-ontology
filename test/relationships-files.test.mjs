import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { IMPACTS } from '../src/relationships.mjs';
import { runRelationshipsCheck } from '../src/cli.mjs';

const read = (path) => JSON.parse(readFileSync(path, 'utf8'));

test('the repository lists pass their own checks', () => assert.deepEqual(runRelationshipsCheck({ root: '.' }), []));

test('B12: the starter set is exactly the reviewed seven', () => {
  const { relationships } = read('relationships/master-list.json');
  assert.deepEqual(relationships.map((e) => [e.name, e.impact, e.alternativeIris ?? [], e.status]), [
    ['contains', 'subject-to-object', ['https://ontology-kit.dev/schema#contains'], 'current'],
    ['communicates-with', 'both', ['https://ontology-kit.dev/schema#communicates-with'], 'current'],
    ['depends-on', 'object-to-subject', [], 'current'],
    ['uses', 'object-to-subject', [], 'current'],
    ['implements', 'object-to-subject', [], 'current'],
    ['governs', 'subject-to-object', [], 'current'],
    ['owns', 'none', [], 'current']]);
});

test('B21: the test list covers every direction, an alternative and both kinds of retirement', () => {
  const { relationships } = read('relationships/test-list.json');
  const current = relationships.filter((e) => e.status === 'current');
  for (const impact of IMPACTS) assert.ok(current.some((e) => e.impact === impact), impact);
  assert.ok(current.some((e) => e.alternativeIris?.length));
  assert.ok(relationships.some((e) => e.status === 'retired' && e.replacedBy));
  assert.ok(relationships.some((e) => e.status === 'retired' && !e.replacedBy));
  assert.ok(relationships.every((e) => e.name.startsWith('example-')));
});

test('B1/B2: the format document names both paths and every direction', () => {
  const doc = readFileSync('docs/relationships.md', 'utf8');
  for (const text of ['relationships/master-list.json', 'relationships/test-list.json', '?ref=', 'schemaVersion', ...IMPACTS]) assert.ok(doc.includes(text), text);
});
