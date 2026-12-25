// Publishes a division whose sources have an invalid graph, uncovered evidence, and a retired source whose repository is
// deleted, then reads the gaps on the inventory page and opens the retired source's knowledge.
// Started by local/verify-source-gaps.sh, which owns the stack and its generated passwords (feature #478, B11, B13 to B16).
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { rmSync } from 'node:fs';
import { join } from 'node:path';
import { chromium } from 'playwright';
import { publish } from '../../src/workspace/publish.mjs';
import { createFixtureDivision } from '../../test/fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from '../../test/fixtures/usage/source-graph.mjs';

const expected = [
  ['example/booking', 'evidence-uncovered', 'vendor/lib.ts lines 1-1 are cited from an area marked excluded: third-party code'],
  ['example/broken', 'graph-unavailable', 'Source graph is invalid: invalid Turtle in graph/graph.ttl'],
  ['example/retired', 'source-retired', 'Source is retired; its data is as last imported at commit '],
];
const division = createFixtureDivision();
const browser = await chromium.launch();
try {
  for (const [id, files] of [['example/booking', usageGraphFiles({ uncoveredEvidence: true })], ['example/broken', { ...usageGraphFiles(), 'graph/graph.ttl': 'not turtle' }], ['example/retired', usageGraphFiles()]]) {
    division.addSource(id); division.commitSource(id, files); division.register(id);
  }
  await division.run('build', { log: () => {} });
  division.retire('example/retired'); division.deleteSource('example/retired');
  await division.run('build', { log: () => {} });
  rmSync(join(division.root, 'sources'), { recursive: true });
  const git = (...args) => execFileSync('git', args, { cwd: division.root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'inherit'] });
  git('init', '-q', '-b', 'main'); git('add', '-A');
  git('-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', 'division');
  const snapshot = await publish({ divisionRoot: division.root });

  const page = await browser.newPage();
  await page.goto(`http://workspace.localhost:${process.env.WORKSPACE_PORT}`);
  await page.getByRole('button', { name: 'Sign in to the workspace' }).click();
  await page.locator('#username').fill('workspace-reader');
  await page.locator('#password').fill(process.env.WORKSPACE_DEV_READER_PASSWORD);
  await page.locator('#kc-login').click();
  await page.getByText(snapshot, { exact: true }).waitFor();
  await page.getByText(/^Coverage gaps \(/).first().click();
  const gaps = await page.locator('details li').allInnerTexts();
  for (const parts of expected) assert.ok(gaps.some(text => parts.every(part => text.includes(part))), `${parts.join(' ')} is not in:\n${gaps.join('\n')}`);
  const node = { sourceId: 'example/retired', kind: 'node', identifier: 'https://example.test/booking/graph#orders-api' };
  await page.goto(`http://workspace.localhost:${process.env.WORKSPACE_PORT}/graph/${Buffer.from(JSON.stringify(node)).toString('base64url')}`);
  await page.getByRole('heading', { level: 1, name: 'orders-api · example/retired', exact: true }).waitFor();
  await page.locator('[data-graph-inspect-edge]').first().click();
  await page.getByRole('region', { name: 'Graph details', exact: true }).getByText('src/orders-api.ts', { exact: false }).first().waitFor();
  console.log(`Snapshot ${snapshot} is active and the workspace shows:\n${gaps.join('\n')}`);
} finally {
  await browser.close();
  division.cleanup();
}
