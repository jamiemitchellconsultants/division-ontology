import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Parser } from 'n3';
import { collectedStatements, parseGraphs, readCited } from '../src/collected-graph-format.mjs';
import { pinGitEnvironment } from './fixtures/deterministic-git.mjs';
import { withPilotFixture } from './fixtures/c4/fixture-repos.mjs';
import { withConfluenceFixture } from './fixtures/impact/confluence-repos.mjs';
import { withMeaningFixture } from './fixtures/impact/meaning-repos.mjs';
import { withPagingFixture } from './fixtures/impact/paging-repos.mjs';
import { PROFILES } from './fixtures/representative/demo-profile.mjs';
import { setup } from './fixtures/representative/setup.mjs';

// Some fixtures commit without setting an identity, which a build machine may not have.
pinGitEnvironment();

const KIT = 'https://ontology-kit.dev/schema#';
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', maxBuffer: 1 << 28 });
const statements = (quads) => [...new Set(quads.map((item) => JSON.stringify([item.subject.id, item.predicate.id, item.object.id])))].sort();

const withProfile = (profile) => async (run) => {
  const directory = mkdtempSync(join(tmpdir(), 'nothing-lost-'));
  try { await run(await setup(join(directory, 'fixture'), { profile })); } finally { rmSync(directory, { recursive: true, force: true }); }
};
const fixtures = { pilot: withPilotFixture, confluence: withConfluenceFixture, meaning: withMeaningFixture, paging: withPagingFixture,
  ...Object.fromEntries(PROFILES.map((profile) => [`representative ${profile}`, withProfile(profile)])) };

// Reads the source with git and n3 alone, so the comparison does not depend on the collector.
for (const [name, withFixture] of Object.entries(fixtures)) {
  test(`Q1: nothing is lost from the ${name} sources`, () => withFixture(async ({ divisionRoot, checkouts }) => {
    const graphs = parseGraphs(readFileSync(join(divisionRoot, 'dist/graphs.nq'), 'utf8'));
    for (const { id, commit } of JSON.parse(readFileSync(join(divisionRoot, 'dist/catalog.json'), 'utf8')).sources) {
      const checkout = checkouts.get(id), show = (path) => git(checkout, 'show', `${commit}:${path}`);
      const original = git(checkout, 'ls-tree', '-r', '--name-only', commit, '--', 'graph').split('\n').filter((path) => path.endsWith('.ttl')).flatMap((path) => new Parser().parse(show(path)));
      const collected = collectedStatements(graphs, id, commit), { evidence } = readCited(collected.cited);
      assert.deepEqual(statements(collected.statements), statements(original), id);
      const value = (subject, term) => original.find((item) => item.subject.value === subject && item.predicate.value === KIT + term).object.value;
      const records = original.filter((item) => item.object.value === `${KIT}GraphEvidence`).map((item) => item.subject.value);
      assert.deepEqual([...evidence.keys()].sort(), [...new Set(records)].sort(), id);
      for (const record of records) assert.equal(evidence.get(record).citedText, show(value(record, 'path')).split('\n').slice(value(record, 'startLine') - 1, value(record, 'endLine')).join('\n'), record);
    }
  }));
}
