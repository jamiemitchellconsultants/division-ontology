# I2. Steward review route: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/relationship-master-list/02-behaviours.md). Delivered here: B13, B14, B15, B16, B17 and B26.
- ADR [0055](../../adr/0055-check-the-list-twice-untrusted-ci-for-feedback-trusted-merge-policy-to-merge.md).
- [Task overview](../../superpowers/plans/relationship-master-list/plan.md).

**Start:** I1 is done and its handoff is posted. Follow the same task routine as I1.

---

## Task 6: Merge policy judges relationship changes (B13, B15, B26, Q2)

### 6.1 Add to `test/merge-policy.test.mjs`

Extend the import line with `RELATIONSHIP_GOVERNED, needsRelationshipCheck, relationshipProblemsFor`, then add:

```js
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
```

### 6.2 `src/merge-policy.mjs`

- Import `checkRelationships`, `formatProblem`, `RELATIONSHIP_LIST_PATH` and `TEST_LIST_PATH` from `./relationships.mjs`.
- Add `export const RELATIONSHIP_GOVERNED = new Set([RELATIONSHIP_LIST_PATH, TEST_LIST_PATH]);` and add both paths to `stewardGoverned`.
- `export function needsRelationshipCheck(changedPaths)` returns true when any path is in `RELATIONSHIP_GOVERNED` or equals `sources.json`.
- `export function relationshipProblemsFor({ changedPaths, readHead, readBase })` returns `needsRelationshipCheck(changedPaths) ? checkRelationships({ readHead, readBase }) : []`.
- `evaluateMergePolicy` takes a new `relationshipProblems = []`. As its first statement: `if (relationshipProblems.length) return { allowed: false, reason: \`relationship list check failed with ${relationshipProblems.length} problem(s)\` };`
- `currentPr()` also returns `headRepo: pr.head.repo.full_name`, `headSha: pr.head.sha` and `baseSha: pr.base.sha`.
- Add the reader:

```js
const RELATIONSHIP_INPUTS = ['division.json', 'core/ontology.ttl', 'sources.json', 'dist/catalog.json', RELATIONSHIP_LIST_PATH, TEST_LIST_PATH];

async function rawFile(repo, path, ref) {
  const response = await fetch(`https://api.github.com/repos/${repo}/contents/${path}?ref=${ref}`, {
    headers: { Authorization: `Bearer ${process.env.GH_TOKEN}`, Accept: 'application/vnd.github.raw+json', 'X-GitHub-Api-Version': '2022-11-28' },
  });
  if (response.status === 404) return null;
  if (!response.ok) throw new Error(`GitHub API contents ${path}: HTTP ${response.status}`);
  return response.text();
}

async function snapshotOf(repo, ref) {
  const files = new Map();
  for (const path of RELATIONSHIP_INPUTS) files.set(path, await rawFile(repo, path, ref));
  return (path) => files.get(path) ?? null;
}
```

- In `checkPr`, after reading `changedPaths`:
  1. When `needsRelationshipCheck(changedPaths)`, compute `relationshipProblems = relationshipProblemsFor({ changedPaths, readHead: await snapshotOf(headRepo, headSha), readBase: await snapshotOf(repo, baseSha) })`. Otherwise use `[]`.
  2. Append `## Relationship list check` and one `- <formatProblem>` line per problem to `process.env.GITHUB_STEP_SUMMARY`, when it is set.
  3. Pass `relationshipProblems` to `evaluateMergePolicy`.

  The candidate's code is never imported or run.
- `.github/workflows/merge-policy.yml` needs no new secret, permission or environment variable: the trusted job already has `GH_TOKEN`, `contents: read` and `pull-requests: read`, and Actions sets `GITHUB_STEP_SUMMARY` itself.

Commit: `feat: steward-govern relationship list changes in the merge policy`

---

## Task 7: Code owners, proposal template and steward guidance (B14, B15, B16, B17, Q5)

### 7.1 Edits

- **`.github/CODEOWNERS`:** add `/relationships/ @jamiemitchellconsultants @james-mitchell-ba` after the `/links/` line.
- **`.github/pull_request_template.md`:** before `## Narrative classification`, add:

  ```markdown
  ## Relationship proposal

  Only for a change to `relationships/`. Delete this section otherwise.

  This pull request and its fork are public. Do not paste private evidence such as page text; an invented example is fine.

  - **Why no current entry fits:**
  - **Example claim, in general terms:**
  - **Near-match considered, and why it is not enough:**
  ```

- **`GOVERNANCE.md`:** add a `## Relationships` section after `## Sources and links`, saying:
  - Division stewards review every change to `relationships/`, and a change merges only with current steward approval.
  - A proposal's pull request is its status: open means pending; merged means accepted, and the entry is listed from the merge commit; closed without merging means rejected.
  - A steward who will not accept a proposal closes it with the reason in a comment, rather than leaving it open.
  - Each entry has one meaning, stated as what kind of relationship it is and what distinguishes it, without using its name to define itself.
  - Stewards decline a proposal that is the inverse of a current entry, such as `dependency-of` beside `depends-on`, or a synonym of one, and point to the existing entry. The supplier swaps subject and object instead.
  - Entries are retired, never deleted. Only definition wording changes in place, and alternative IRIs may be added. A change of meaning or direction retires the entry and adds a new one.
  - Everything in the list and its review is public.
- **`docs/relationships.md`:** add a `## Proposing a relationship` section. It covers forking the division repository, adding one entry, filling in the template section, the checks that run, steward approval, and the three statuses.

### 7.2 `test/relationships-review-docs.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadDivision } from '../src/division.mjs';

const read = (path) => readFileSync(path, 'utf8');

test('B15/B26: CODEOWNERS gives relationships/ to exactly the division stewards', () => {
  const line = read('.github/CODEOWNERS').split('\n').find((l) => l.startsWith('/relationships/'));
  assert.ok(line);
  assert.deepEqual(line.split(/\s+/).slice(1).sort(), loadDivision('.').stewards.map((s) => `@${s}`).sort());
});

test('B14/Q5: the proposal template asks the three questions and warns that it is public', () => {
  const template = read('.github/pull_request_template.md');
  for (const text of ['## Relationship proposal', 'Why no current entry fits', 'Example claim, in general terms', 'Near-match considered', 'public', 'private evidence']) assert.ok(template.includes(text), text);
});

test('B16/B17: governance states the statuses, closing with a reason, and declining inverses and synonyms', () => {
  const governance = read('GOVERNANCE.md');
  for (const text of ['## Relationships', 'open means pending', 'merged means accepted', 'closed without merging means rejected', 'reason', 'inverse', 'synonym', 'retired, never deleted']) assert.ok(governance.includes(text), text);
});
```

Commit: `docs: describe the relationship proposal and review route`

**I2 boundary:** run `npm test`, push, and check CI. Post the increment handoff naming I2 done, B13–B17 and B26, and I3 as next. Then stop.
