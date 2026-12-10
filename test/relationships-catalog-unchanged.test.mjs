import test from 'node:test';
import assert from 'node:assert/strict';
import { cpSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { runCli } from '../src/cli.mjs';

const distFiles = ['dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq'];
const snapshot = (root) => distFiles.map((p) => readFileSync(join(root, p)));

test('B4: lists and declarations never change the generated catalog', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('fixture/a');
    division.register('fixture/a');
    await runCli(['build'], { root: division.root, grantProvider: null });
    const plain = snapshot(division.root);

    mkdirSync(join(division.root, 'relationships'), { recursive: true });
    cpSync('relationships/test-list.json', join(division.root, 'relationships/test-list.json'));
    writeFileSync(join(division.root, 'relationships/master-list.json'), '{"schemaVersion":1,"relationships":[]}\n');
    await runCli(['build'], { root: division.root, grantProvider: null });
    assert.deepEqual(snapshot(division.root), plain, 'lists');

    const manifestPath = join(division.root, 'sources.json');
    const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
    manifest.sources[0].relationshipNames = 'not a list';
    writeFileSync(manifestPath, JSON.stringify(manifest));
    await runCli(['build'], { root: division.root, grantProvider: null });
    assert.deepEqual(snapshot(division.root), plain, 'malformed registered declaration (Review focus 3)');
  } finally { division.cleanup(); }
});
