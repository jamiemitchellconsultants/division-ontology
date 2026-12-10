import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

// B24: nothing that runs, checks or tests this repository names a particular consuming tool.
const consumer = ['confluence', 'ontology', 'import'].join('-');
const roots = ['src', 'scripts', 'runtime', '.github', 'test'];
const skipped = new Set(['bin', 'obj', 'node_modules', '.git']);

function* files(dir) {
  for (const name of readdirSync(dir)) {
    if (skipped.has(name)) continue;
    const path = join(dir, name);
    if (statSync(path).isDirectory()) yield* files(path);
    else yield path;
  }
}

test('B24: no code, check, workflow or test names a consuming tool', () => {
  const offenders = [];
  for (const root of roots) for (const path of files(root)) {
    const buffer = readFileSync(path);
    if (buffer.includes(0)) continue;
    if (buffer.toString('utf8').toLowerCase().includes(consumer)) offenders.push(path);
  }
  assert.deepEqual(offenders, []);
});
