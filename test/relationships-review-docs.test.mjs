import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadDivision } from '../src/division.mjs';

const read = (path) => readFileSync(path, 'utf8');

test('B15/B26: CODEOWNERS gives relationships/ to exactly the division stewards', () => {
  const line = read('.github/CODEOWNERS').split('\n').find((l) => l.startsWith('/relationships/'));
  assert.ok(line);
  assert.deepEqual(line.split(/\s+/).slice(1).sort(), loadDivision('.').stewards.map((s) => `@${s}`).sort());
});

test('B14/Q5: the proposal template asks the three questions and warns that it is public', () => {
  const template = read('.github/pull_request_template.md');
  for (const text of ['## Relationship proposal', 'Why no current entry fits', 'Example claim, in general terms', 'Near-match considered', 'public', 'private evidence']) assert.ok(template.includes(text), text);
});

test('B16/B17: governance states the statuses, closing with a reason, and declining inverses and synonyms', () => {
  const governance = read('GOVERNANCE.md');
  for (const text of ['## Relationships', 'open means pending', 'merged means accepted', 'closed without merging means rejected', 'reason', 'inverse', 'synonym', 'retired, never deleted']) assert.ok(governance.includes(text), text);
});
