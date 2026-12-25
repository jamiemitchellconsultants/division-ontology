import test from 'node:test';
import assert from 'node:assert/strict';
import { appendFileSync, mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { verifyRefresh } from '../src/verify-refresh.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { blobId, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const ID = 'example/booking';
const quiet = { log: () => {} };

async function withRefresh(run) {
  const division = createFixtureDivision();
  try {
    const files = usageGraphFiles();
    division.addSource(ID); division.commitSource(ID, files); division.register(ID);
    mkdirSync(join(division.root, 'c4'));
    writeFileSync(join(division.root, 'c4/bindings.json'), JSON.stringify({ schemaVersion: 1, bindings: [{ identityEvidence: { sourceId: ID, path: 'src/symbols.ts', startLine: 2, endLine: 2, blobId: blobId(files['src/symbols.ts']), reason: 'reviewed' } }] }));
    await division.run('build', quiet);
    division.commitSource(ID, { 'graph/graph.ttl': files['graph/graph.ttl'].replace('rdfs:label "pg"', 'rdfs:label "PostgreSQL"') });
    const candidate = division.cloneRoot();
    await division.run('build', { root: candidate, ...quiet });
    const changedPaths = ['dist/catalog.json', 'dist/catalog.md', 'dist/graphs.nq', 'dist/usage.json'];
    const verify = () => verifyRefresh({ baseRoot: division.root, candidateDist: join(candidate, 'dist'), changedPaths, checkoutOverrides: division.overrides(), grantProvider: division.provider, urlFor: division.urlFor });
    await run({ division, candidate, changedPaths, verify });
  } finally { division.cleanup(); }
}

test('B10: a graph change, with binding lines, is verified and merges without a steward', () => withRefresh(async ({ division, candidate, changedPaths, verify }) => {
  assert.match(division.dist('graphs.nq', candidate), /"PostgreSQL"/);
  assert.match(division.dist('graphs.nq', candidate), /binding-evidence/);
  const classification = await verify();
  assert.deepEqual(classification, { mode: 'automatic', reasons: [] });
  assert.equal(evaluateMergePolicy({ changedPaths, classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed, true);
}));

test('B10: a graphs.nq that differs from a fresh build is refused', () => withRefresh(async ({ candidate, verify }) => {
  appendFileSync(join(candidate, 'dist/graphs.nq'), '<urn:x> <urn:y> "tampered" <urn:z> .\n');
  await assert.rejects(verify(), /dist\/graphs\.nq does not match a fresh build/);
}));
