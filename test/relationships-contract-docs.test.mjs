import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const doc = readFileSync('docs/relationships.md', 'utf8');

test('B27: the consumer contract covers every item', () => {
  for (const heading of ['## For consumers', '## Location', '## Format and versions', '## Entries', '## IRIs', '## Proposing a relationship', '## Resolution', '## Declaring relationship names']) {
    assert.ok(doc.includes(heading), heading);
  }
  for (const text of ['relationships/master-list.json', 'relationships/test-list.json', '.division-relationships.json', 'relationshipNames', 'retired', 'current',
    'updates this document in the same pull request']) assert.ok(doc.includes(text), text);
});

test('B27: the contract is written for consumers in general', () => {
  assert.ok(!doc.toLowerCase().includes(['confluence', 'ontology', 'import'].join('-')));
  assert.ok(readFileSync('README.md', 'utf8').includes('docs/relationships.md'));
});
