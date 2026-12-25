import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { validateDivision } from '../src/division.mjs';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { USAGE_KINDS } from '../src/usage-format.mjs';
import { KIT_KINDS, kindsOutsideKit } from '../src/usage.mjs';
import { projectUsage } from './fixtures/usage/project.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { G, KIT, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const valid = { namespace: 'https://example.test/division#', stewards: ['steward-one'] };
const CUSTOM = 'https://example.test/kinds#service';

test('B27: division.json may list usage kinds, and validateDivision returns them', () => {
  assert.deepEqual(validateDivision({ ...valid, usageKinds: [KIT + 'source-symbol', CUSTOM] }), { ...valid, usageKinds: [KIT + 'source-symbol', CUSTOM] });
  assert.deepEqual(validateDivision(valid), valid, 'no key, no usageKinds');
});

test('ADR 0064: a malformed usageKinds list is refused', () => {
  for (const usageKinds of [[], 'kit:system', [KIT + 'system', KIT + 'system'], ['system'], [1], [null]]) {
    assert.throws(() => validateDivision({ ...valid, usageKinds }), /usageKinds must be a non-empty list of distinct absolute kind IRIs/, JSON.stringify(usageKinds));
  }
});

test('ADR 0064: the five defaults are kit kinds, and other kinds are reported', () => {
  assert.deepEqual(kindsOutsideKit(USAGE_KINDS), []);
  assert.equal(KIT_KINDS.length, 11);
  assert.deepEqual(kindsOutsideKit([KIT + 'test', CUSTOM]), [CUSTOM]);
});

function project(usageKinds) {
  const source = createGraphSource(usageGraphFiles());
  try { return projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, usageKinds }); } finally { source.cleanup(); }
}

test('B27: the projector includes assertions by the division\'s kinds, counts against them, and keeps decision records', () => {
  const usage = project([KIT + 'source-symbol']);
  const ids = usage.records.map((record) => record.id).sort();
  assert.deepEqual(ids, [G + 'a-calls', G + 'adr-1', G + 'adr-2']);
  assert.deepEqual(usage.leftOut, { inferred: 2, noUsageKind: 3, noCoveredEvidence: 0 });
  assert.deepEqual(project(undefined).records.length, 5, 'without a list the defaults apply (B3)');
});

test('B27: a division\'s usage kinds reach every source in the build, and a non-kit kind is noted once', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.commitSource('example/booking', usageGraphFiles());
    division.register('example/booking', { publishUsage: true });
    const path = join(division.root, 'division.json');
    writeFileSync(path, JSON.stringify({ ...JSON.parse(readFileSync(path, 'utf8')), usageKinds: [KIT + 'source-symbol', CUSTOM] }));
    const lines = [];
    await division.run('build', { log: (line) => lines.push(line) });
    const entry = JSON.parse(division.dist('usage.json')).sources[0];
    assert.ok(entry.records.some((record) => record.id === G + 'a-calls'));
    assert.ok(!entry.records.some((record) => record.id === G + 'a-depends'));
    assert.deepEqual(lines, [`usage kinds: ${CUSTOM} is not an Ontology Kit kind`]);
    await division.run('check', { log: () => {} });
  } finally { division.cleanup(); }
});

test('B27: choosing usage kinds is a steward-reviewed change to division.json', () => {
  const decision = evaluateMergePolicy({ changedPaths: ['division.json'], classification: { mode: 'review', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(decision.allowed, false);
});
