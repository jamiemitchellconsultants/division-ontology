import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { GIT_MAX_BUFFER_ENV } from '../src/c4/git.mjs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

test('B27: the documentation describes usageKinds, its example and its review', () => {
  const format = read('docs/usage-projection.md');
  assert.match(format, /## Choosing usage kinds/);
  const example = /## Choosing usage kinds[\s\S]*?```json\n([\s\S]*?)```/.exec(format)[1];
  assert.ok(Array.isArray(JSON.parse(example).usageKinds));
  assert.match(read('GOVERNANCE.md'), /`usageKinds` in `division\.json`/);
});

test('B7: the documentation says uncovered evidence is dropped and counted, not a reason to refuse the graph', () => {
  for (const path of ['docs/usage-projection.md', 'GOVERNANCE.md']) assert.match(read(path), /build log/, path);
  assert.match(read('docs/usage-projection.md'), /never a reason to treat the graph as invalid/);
});

test('ADR 0064: the documentation names the git buffer variable', () => {
  for (const path of ['docs/usage-projection.md', 'README.md']) assert.ok(read(path).includes(GIT_MAX_BUFFER_ENV), path);
});
