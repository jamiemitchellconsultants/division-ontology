import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { REASONS, STATUSES, ROLES, validateProjection } from '../src/usage-format.mjs';

const doc = readFileSync(new URL('../docs/usage-projection.md', import.meta.url), 'utf8');

test('B19: the format document names every field, status, reason code and role', () => {
  const fields = ['schemaVersion', 'division', 'catalog', 'sha256', 'sources', 'id', 'origin', 'url', 'commit', 'stale', 'status', 'reason',
    'leftOut', 'inferred', 'noUsageKind', 'noCoveredEvidence', 'nodes', 'records', 'iri', 'label', 'kind', 'denotes', 'designStatus',
    'type', 'subject', 'relationship', 'object', 'basis', 'evidence', 'path', 'startLine', 'endLine', 'blobId', 'lineCount', 'role'];
  for (const name of [...fields, ...STATUSES, ...Object.values(REASONS).flat(), ...ROLES]) assert.match(doc, new RegExp('`[^`]*\\b' + name + '\\b[^`]*`'), name);
});

test('B19, Q6: the document example is a valid version 1 projection', () => {
  const example = /## Example\n\n```json\n([\s\S]*?)\n```/.exec(doc);
  assert.ok(example, 'the document has a JSON example');
  assert.deepEqual(validateProjection(JSON.parse(example[1])), []);
});

test('Q6: the document says the format is closed and versioned', () => {
  assert.match(doc, /The format is closed/);
  assert.match(doc, /new version/);
});
