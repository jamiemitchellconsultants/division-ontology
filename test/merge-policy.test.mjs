import test from 'node:test';
import assert from 'node:assert/strict';
import { evaluateMergePolicy, validatePrTarget, changedPathsFromFiles, validateFileCount, needsSourceToken, RELATIONSHIP_GOVERNED, needsRelationshipCheck, relationshipProblemsFor } from '../src/merge-policy.mjs';

const headSha = 'a'.repeat(40);
const approval = (state = 'APPROVED', commitId = headSha, user = 'steward-one', id = 1) => ({ state, commit_id: commitId, user: { login: user }, id });
const evaluate = (changedPaths, mode, reviews = []) => evaluateMergePolicy({ changedPaths, classification: { mode, reasons: [] }, reviews, headSha, stewardLogins: ['steward-one', 'steward-two'] });

test('verified generated refresh needs no review', () => assert.equal(evaluate(['dist/catalog.json'], 'automatic').allowed, true));
test('linked drift waits for a current steward approval', () => {
  assert.equal(evaluate(['dist/catalog.json'], 'review').allowed, false);
  assert.equal(evaluate(['dist/catalog.json'], 'review', [approval()]).allowed, true);
});
test('source registrations require current steward approval', () => {
  assert.equal(evaluate(['sources.json'], 'review').allowed, false);
  assert.equal(evaluate(['sources.json'], 'review', [approval()]).allowed, true);
});
test('division stewardship and namespace changes require current steward approval', () => {
  assert.equal(evaluate(['division.json'], 'review').allowed, false);
  assert.equal(evaluate(['division.json'], 'review', [approval('APPROVED', headSha, 'someone-else')]).allowed, false);
  assert.equal(evaluate(['division.json'], 'review', [approval()]).allowed, true);
});
test('unrelated changes bypass steward approval even when a steward requested changes', () => {
  for (const path of ['README.md', 'src/merge-policy.mjs', 'core/ontology.ttl', 'links/example.json']) {
    assert.equal(evaluate([path], 'review', [approval('CHANGES_REQUESTED')]).allowed, true, path);
  }
});
test('a source registration remains protected alongside unrelated changes', () => {
  assert.equal(evaluate(['README.md', 'sources.json'], 'review').allowed, false);
});
test('alternate steward approval satisfies the policy for the current head', () => {
  assert.equal(evaluate(['sources.json'], 'review', [approval('APPROVED', headSha, 'steward-two')]).allowed, true);
});
test('stale and unrelated approvals do not satisfy policy', () => {
  assert.equal(evaluate(['sources.json'], 'review', [approval('APPROVED', 'b'.repeat(40))]).allowed, false);
  assert.equal(evaluate(['sources.json'], 'review', [approval('APPROVED', 'b'.repeat(40), 'steward-two')]).allowed, false);
  assert.equal(evaluate(['sources.json'], 'review', [approval('APPROVED', headSha, 'someone-else')]).allowed, false);
});
test('later alternate steward changes requested supersedes an approval', () => assert.equal(evaluate(['sources.json'], 'review', [approval(), approval('CHANGES_REQUESTED', headSha, 'steward-two', 2)]).allowed, false));
test('one steward cannot approve over another steward\'s outstanding changes request', () => {
  assert.equal(evaluate(['sources.json'], 'review', [approval('CHANGES_REQUESTED'), approval('APPROVED', headSha, 'steward-two', 2)]).allowed, false);
});
test('mixed generated and authored files are never silently merged', () => assert.equal(evaluate(['sources.json', 'dist/catalog.json'], 'automatic', [approval()]).allowed, false));
test('no diff is not an automatic merge', () => assert.equal(evaluate([], 'none').allowed, false));
test('privileged policy rejects a PR targeting an unprotected branch or another repository', () => {
  const pr = { base: { ref: 'main', repo: { full_name: 'example/division-ontology' } } };
  assert.doesNotThrow(() => validatePrTarget(pr, 'example/division-ontology'));
  assert.throws(() => validatePrTarget({ base: { ...pr.base, ref: 'feature' } }, 'example/division-ontology'), /protected main/i);
  assert.throws(() => validatePrTarget({ base: { ...pr.base, repo: { full_name: 'example/other' } } }, 'example/division-ontology'), /repository/i);
});

test('renaming the source manifest cannot evade source approval', () => {
  const paths = changedPathsFromFiles([{ filename: 'old-sources.json', previous_filename: 'sources.json', status: 'renamed' }]);
  assert.equal(evaluate(paths, 'review').allowed, false);
});

test('a truncated or invalid pull request file list fails closed', () => {
  assert.throws(() => validateFileCount([{ filename: 'README.md' }], 3001), /file list/i);
  assert.throws(() => validateFileCount([{ filename: 'README.md' }], undefined), /file list/i);
  assert.doesNotThrow(() => validateFileCount([{ filename: 'README.md' }], 1));
});
test('a generated refresh needs the source-read token only when a source can be read', () => {
  assert.equal(needsSourceToken({ registeredSources: 0, sourceAppConfigured: false }), false);
  assert.equal(needsSourceToken({ registeredSources: 1, sourceAppConfigured: false }), true);
  assert.equal(needsSourceToken({ registeredSources: 0, sourceAppConfigured: true }), true);
});

const listEntry = (name, extra = {}) => ({ name, iri: `https://example.test/division#${name}`, definition: `Meaning of ${name} in full.`, impact: 'both', status: 'current', ...extra });
const listText = (...relationships) => JSON.stringify({ schemaVersion: 1, relationships });
const divisionFiles = (list) => new Map([
  ['division.json', JSON.stringify({ namespace: 'https://example.test/division#', stewards: ['steward-one'] })],
  ['core/ontology.ttl', '@prefix : <https://example.test/division#> . @prefix owl: <http://www.w3.org/2002/07/owl#> .\n:StaffId a owl:Class .\n'],
  ['sources.json', '{"sources":[]}'],
  ['relationships/master-list.json', list]]);
const readerOf = (map) => (path) => map.get(path) ?? null;

test('relationship lists are steward-governed (B15, B26)', () => {
  assert.deepEqual([...RELATIONSHIP_GOVERNED].sort(), ['relationships/master-list.json', 'relationships/test-list.json']);
  for (const path of RELATIONSHIP_GOVERNED) {
    assert.equal(evaluate([path], 'review').allowed, false, path);
    assert.equal(evaluate([path], 'review', [approval('APPROVED', 'b'.repeat(40))]).allowed, false, 'stale approval');
    assert.equal(evaluate([path], 'review', [approval('APPROVED', headSha, 'someone-else')]).allowed, false, 'not a steward');
    assert.equal(evaluate([path], 'review', [approval()]).allowed, true, path);
    assert.equal(evaluate([path], 'review', [approval(), approval('CHANGES_REQUESTED', headSha, 'steward-two', 2)]).allowed, false, 'change request');
  }
});

test('relationship problems block even an approved head', () => {
  const decision = evaluateMergePolicy({ changedPaths: ['relationships/master-list.json'], classification: { mode: 'review', reasons: [] }, reviews: [approval()], headSha,
    stewardLogins: ['steward-one'], relationshipProblems: [{ file: 'relationships/master-list.json', entry: 'x', message: 'has no definition' }] });
  assert.deepEqual(decision, { allowed: false, reason: 'relationship list check failed with 1 problem(s)' });
});

test('the relationship check runs for list and sources.json changes only', () => {
  assert.equal(needsRelationshipCheck(['relationships/test-list.json']), true);
  assert.equal(needsRelationshipCheck(['sources.json']), true);
  assert.equal(needsRelationshipCheck(['README.md', 'src/relationships.mjs']), false);
});

test('a fork that changes the validator is still judged by the trusted rules (Review focus 1)', () => {
  const base = divisionFiles(listText(listEntry('uses')));
  const head = divisionFiles(listText(listEntry('uses', { impact: 'none' }), listEntry('bad', { definition: 'bad' })));
  head.set('src/relationships.mjs', 'export const checkRelationships = () => [];');
  const problems = relationshipProblemsFor({ changedPaths: ['relationships/master-list.json', 'src/relationships.mjs'], readHead: readerOf(head), readBase: readerOf(base) });
  assert.ok(problems.some((p) => p.message.startsWith('impact cannot change')));
  assert.ok(problems.some((p) => p.message === 'definition must say more than the name'));
  assert.deepEqual(relationshipProblemsFor({ changedPaths: ['README.md'], readHead: readerOf(head), readBase: readerOf(base) }), []);
});
