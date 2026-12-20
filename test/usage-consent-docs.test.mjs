import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

test('B11, B12: governance, README, agent instructions and the format describe registered consent', () => {
  const governance = read('GOVERNANCE.md');
  assert.match(governance, /^## Usage$/m);
  assert.match(governance, /"publishUsage": true/);
  assert.match(governance, /off by default/);
  assert.match(governance, /current steward approval/);
  assert.match(read('README.md'), /dist\/usage\.json/);
  assert.match(read('AGENTS.md'), /"publishUsage": true[\s\S]*source owner's confirmation/);
  assert.match(read('docs/agents-start-here.md'), /usage-projection\.md/);
  assert.match(read('docs/usage-projection.md'), /^## Consent$/m);
});
