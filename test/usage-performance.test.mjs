import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { projectUsage } from './fixtures/usage/project.mjs';
import { renderUsage } from '../src/usage-format.mjs';
import { createGraphSource, largeUsageGraphFiles } from './fixtures/usage/source-graph.mjs';

test('Q1: projecting a reference-size source graph adds at most 60 seconds', { timeout: 180000 }, () => {
  const source = createGraphSource(largeUsageGraphFiles());
  try {
    const started = process.hrtime.bigint();
    const usage = projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
    const text = renderUsage({ namespace: 'https://example.test/division#', catalogJson: '{}\n',
      sources: [{ id: 'example/large', origin: 'registered', url: source.dir, commit: source.commit, stale: false, usage }] });
    const seconds = Number(process.hrtime.bigint() - started) / 1e9;
    assert.equal(usage.status, 'available');
    assert.equal(usage.records.length, 50000);
    assert.ok(text.length > 0);
    assert.ok(seconds <= 60, `projection took ${seconds.toFixed(1)} s`);
  } finally { source.cleanup(); }
});

test('B13, B14: the documentation describes granted consent, its scope, withdrawal and history', () => {
  const docs = ['docs/usage-projection.md', 'GOVERNANCE.md'].map((path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8'));
  for (const text of docs) {
    assert.match(text, /\.division-usage\.json/);
    assert.match(text, /every division the repository is granted to/);
    assert.match(text, /git history/);
  }
  assert.match(readFileSync(new URL('../AGENTS.md', import.meta.url), 'utf8'), /\.division-usage\.json/);
});

test('B25, B26: the documentation describes consent problems, unused keys and the divisions list', () => {
  for (const path of ['docs/usage-projection.md', 'GOVERNANCE.md']) {
    const text = readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');
    assert.match(text, /`divisions`/, path);
    assert.match(text, /build log/, path);
    assert.match(text, /invalid consent|consent-invalid/, path);
  }
  assert.match(readFileSync(new URL('../AGENTS.md', import.meta.url), 'utf8'), /`divisions`/);
});
