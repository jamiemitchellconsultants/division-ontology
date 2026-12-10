# I1. List contract and checks: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/relationship-master-list/02-behaviours.md). Delivered here: B1, B2, B7, B8, B9, B10, B11, B12, B19, B21 and B23.
- [Architecture](../../features/relationship-master-list/03-architecture.md). ADRs [0053](../../adr/0053-publish-the-relationship-master-list-as-versioned-json-in-relationships.md), [0054](../../adr/0054-name-relationship-iris-after-the-division-namespace-and-the-name.md) and [0055](../../adr/0055-check-the-list-twice-untrusted-ci-for-feedback-trusted-merge-policy-to-merge.md).
- [Task overview](../../superpowers/plans/relationship-master-list/plan.md): read its Global constraints first.

**Branch:** `feature/relationship-master-list/dev-build`. **Start:** the plan pull request is merged.

**Every task:**
1. Write the test file shown, and run it to see it fail.
2. Write the code, and run `npm test` to see everything pass.
3. Review the staged diff with `git diff --cached` and `git diff --cached --check`.
4. Commit with the message given, then push.

Never stage `dist/`.

---

## Task 1: List parsing and entry rules (B7–B10, B19, Q4)

### 1.1 `test/relationships-entries.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { IMPACTS, STATUSES, formatProblem, parseList, validateList, validateForPackaging } from '../src/relationships.mjs';

const NS = 'https://example.test/division#';
const FILE = 'relationships/master-list.json';
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `A test relationship called ${name} with a real meaning.`, impact: 'both', status: 'current', ...extra });
const list = (...relationships) => ({ schemaVersion: 1, relationships });
const check = (value, coreIris = new Set()) => validateList(value, { file: FILE, namespace: NS, coreIris }).map(formatProblem);
const has = (problems, text) => assert.ok(problems.some((p) => p.includes(text)), `expected "${text}" in ${JSON.stringify(problems)}`);

test('constants match the behaviours', () => {
  assert.deepEqual(IMPACTS, ['subject-to-object', 'object-to-subject', 'both', 'none']);
  assert.deepEqual(STATUSES, ['current', 'retired']);
});

test('a complete list passes', () => assert.deepEqual(check(list(entry('depends-on'), entry('uses', { impact: 'none' }))), []));

test('parseList reports unusable files once', () => {
  assert.match(formatProblem(parseList('{', FILE).problems[0]), /is not valid JSON/);
  assert.match(formatProblem(parseList('[]', FILE).problems[0]), /must be a JSON object/);
  assert.match(formatProblem(parseList('{"schemaVersion":2,"relationships":[]}', FILE).problems[0]), /schemaVersion must be 1/);
  assert.match(formatProblem(parseList('{"schemaVersion":1}', FILE).problems[0]), /relationships must be an array/);
  assert.equal(parseList('{"schemaVersion":1,"relationships":[]}', FILE).problems.length, 0);
});

test('B7: every required field is present and valid', () => {
  for (const field of ['name', 'iri', 'definition', 'impact', 'status']) {
    const bad = entry('depends-on'); delete bad[field];
    has(check(list(bad)), `has no ${field}`);
  }
  has(check(list(entry('depends-on', { impact: 'sometimes' }))), 'impact must be one of');
  has(check(list(entry('depends-on', { status: 'draft' }))), 'status must be current or retired');
  has(check(list(entry('depends-on', { colour: 'red' }))), 'has unknown field colour');
});

test('B8: names follow the identifier rule', () => {
  for (const name of ['1st', '-x', 'has space', 'dot.ted', 'a'.repeat(65)]) has(check(list(entry(name))), 'name must start with a letter');
  assert.deepEqual(check(list(entry('a'.repeat(64)), entry('B_2-c'))), []);
});

test('B9: names and IRIs are unique, under the namespace, and not core terms', () => {
  has(check(list(entry('uses'), entry('Uses'))), 'name duplicates uses ignoring case');
  has(check(list(entry('uses'), { ...entry('other'), iri: NS + 'uses' })), 'iri duplicates uses');
  has(check(list({ ...entry('uses'), iri: 'https://elsewhere.test/#uses' })), 'iri must be under the division namespace');
  has(check(list({ ...entry('uses'), iri: NS + 'used' })), `iri must be ${NS}uses`);
  has(check(list(entry('StaffId')), new Set([NS + 'StaffId'])), 'iri is a core ontology term');
  has(check(list(entry('a', { alternativeIris: ['https://kit.test/#x'] }), entry('b', { alternativeIris: ['https://kit.test/#x'] }))), 'alternative IRI https://kit.test/#x is also on a');
  has(check(list(entry('a', { alternativeIris: [NS + 'b'] }), entry('b'))), 'is under the division namespace');
  has(check(list(entry('a', { alternativeIris: 'https://kit.test/#x' }))), 'alternativeIris must be a list of HTTP IRIs');
});

test('B10: a definition says more than the name', () => {
  has(check(list(entry('depends-on', { definition: 'Depends_On' }))), 'definition must say more than the name');
  has(check(list(entry('depends-on', { definition: '   ' }))), 'has no definition');
  assert.deepEqual(check(list(entry('depends-on', { definition: 'depends on' }))), []);
});

test('B18/B19: retirement fields and replacements', () => {
  const retired = (extra) => entry('old', { status: 'retired', ...extra });
  assert.deepEqual(check(list(entry('new'), retired({ replacedBy: 'new', retirementReason: 'Merged into new.' }))), []);
  assert.deepEqual(check(list(retired({}))), []);
  has(check(list(entry('old', { replacedBy: 'x' }))), 'only a retired entry has replacedBy or retirementReason');
  has(check(list(retired({ replacedBy: 'missing' }))), 'replacement missing is not in the list');
  has(check(list(retired({ replacedBy: 'gone' }), entry('gone', { status: 'retired' }))), 'replacement gone is retired');
});

test('Q4: every list validateList accepts passes the pre-feature reader rules', () => {
  const accepted = list(entry('a', { alternativeIris: ['https://kit.test/#a'] }), entry('b', { status: 'retired' }));
  assert.deepEqual(check(accepted), []);
  const iris = new Set();
  for (const e of accepted.relationships) {
    assert.ok(typeof e.iri === 'string' && e.iri && !iris.has(e.iri)); iris.add(e.iri);
    assert.ok(IMPACTS.includes(e.impact));
  }
});

test('packaging accepts legacy and new lists and rejects unusable ones', () => {
  assert.equal(validateForPackaging(JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'https://kit.test/#contains', impact: 'both' }] })).relationships.length, 1);
  assert.equal(validateForPackaging(JSON.stringify(list(entry('a', { alternativeIris: ['https://kit.test/#a'] })))).relationships.length, 1);
  for (const bad of ['{', JSON.stringify({ schemaVersion: 2, relationships: [] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'sometimes' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none' }, { iri: 'x', impact: 'both' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ impact: 'none' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', name: '1bad' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', status: 'draft' }] }),
    JSON.stringify({ schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', alternativeIris: 'y' }] })]) {
    assert.throws(() => validateForPackaging(bad), /^Error: invalid relationship master list$/);
  }
});
```

### 1.2 `src/relationships.mjs` (first part)

```js
// Relationship master list rules (feature #387, ADRs 0053–0056). Pure functions: no file or network access, never writes.

export const RELATIONSHIP_LIST_PATH = 'relationships/master-list.json';
export const TEST_LIST_PATH = 'relationships/test-list.json';
export const DECLARATION_PATH = '.division-relationships.json';
export const IMPACTS = ['subject-to-object', 'object-to-subject', 'both', 'none'];
export const STATUSES = ['current', 'retired'];

const NAME = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
const HTTP_IRI = /^https?:\/\/\S+$/;
const ENTRY_KEYS = new Set(['name', 'iri', 'definition', 'impact', 'status', 'alternativeIris', 'replacedBy', 'retirementReason']);
const PACKAGING = 'invalid relationship master list';

const problem = (file, entry, message) => ({ file, entry, message });
export const formatProblem = (p) => `${p.file}: ${p.entry}: ${p.message}`;
const text = (value) => typeof value === 'string' && value.trim() !== '';
const labelOf = (entry, index) => (text(entry?.name) ? entry.name : `entry ${index + 1}`);
const squash = (value) => value.toLowerCase().replace(/[-_]/g, '');

export function parseList(raw, file) {
  let list;
  try { list = JSON.parse(raw); } catch { return { list: null, problems: [problem(file, 'list', 'is not valid JSON')] }; }
  if (!list || typeof list !== 'object' || Array.isArray(list)) return { list: null, problems: [problem(file, 'list', 'must be a JSON object')] };
  if (list.schemaVersion !== 1) return { list: null, problems: [problem(file, 'list', 'schemaVersion must be 1')] };
  if (!Array.isArray(list.relationships)) return { list: null, problems: [problem(file, 'list', 'relationships must be an array')] };
  return { list, problems: [] };
}
```

`validateList(list, { file, namespace, coreIris = new Set() })` walks the entries once, keeping three maps: lower-cased name → label, IRI → label, and alternative IRI → label. For each entry it adds these problems, using exactly the messages the test matches:

- the entry is not an object: `must be a JSON object` (skip the rest of the rules for that entry);
- for each key not in `ENTRY_KEYS`: `has unknown field <key>`;
- for each of `name`, `iri`, `definition`, `impact` and `status` that is not non-blank text: `has no <field>`;
- `impact` is text but not in `IMPACTS`: `impact must be one of subject-to-object, object-to-subject, both, none`;
- `status` is text but not in `STATUSES`: `status must be current or retired`;
- `name` is text and fails `NAME`: `name must start with a letter, use only letters, digits, hyphen and underscore, and be at most 64 characters`;
- the lower-cased name was seen before: `name duplicates <first label> ignoring case`;
- the IRI was seen before: `iri duplicates <first label>`;
- the IRI does not start with `namespace`: `iri must be under the division namespace <namespace>`. Otherwise, if the name is text and the IRI is not `namespace + name`: `iri must be <namespace><name>`;
- `coreIris` has the IRI: `iri is a core ontology term`;
- `alternativeIris` is present but not an array of strings matching `HTTP_IRI`: `alternativeIris must be a list of HTTP IRIs`. Otherwise, for each alternative:
  - it starts with `namespace`: `alternative IRI <alt> is under the division namespace`;
  - it was seen before: `alternative IRI <alt> is also on <first label>`;
- `definition` and `name` are text and `squash(definition) === squash(name)`: `definition must say more than the name`;
- `status === 'current'` and `replacedBy` or `retirementReason` is present: `only a retired entry has replacedBy or retirementReason`;
- `replacedBy` or `retirementReason` is present but not non-blank text: `<key> must be text`.

After the walk:

- for each alternative IRI that is also an entry IRI: `alternative IRI <alt> is the IRI of <label>`;
- for each entry with a text `replacedBy`:
  - when no entry has that exact name: `replacement <name> is not in the list`;
  - when the named entry's status is not `current`: `replacement <name> is retired`.

Every problem uses `problem(file, labelOf(entry, index), message)`.

`validateForPackaging(raw)` returns the parsed list or throws `new Error('invalid relationship master list')`. It checks only what a reader needs: `parseList` succeeds; each entry has a non-empty unique string `iri` and an `impact` in `IMPACTS`; an optional `name` matches `NAME`; an optional `status` is in `STATUSES`; an optional `alternativeIris` is an array of strings; and an optional `replacedBy` is a string. It does not apply the namespace, definition or uniqueness-by-name rules, so the existing impact corpus lists stay valid and byte-identical.

Commit: `feat: validate relationship list entries`

---

## Task 2: Base comparison and test-list overlap (B11, B18, B19, B21, B23)

### 2.1 `test/relationships-compare.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { checkOverlap, compareLists, formatProblem } from '../src/relationships.mjs';

const NS = 'https://example.test/division#';
const FILE = 'relationships/master-list.json';
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `Meaning of ${name} in full.`, impact: 'both', status: 'current', ...extra });
const list = (...relationships) => ({ schemaVersion: 1, relationships });
const diff = (base, head) => compareLists(base, head, FILE).map(formatProblem);
const has = (problems, text) => assert.ok(problems.some((p) => p.includes(text)), `expected "${text}" in ${JSON.stringify(problems)}`);

test('B11: definition wording, added alternatives, retiring and new entries pass', () => {
  const base = list(entry('uses', { alternativeIris: ['https://kit.test/#uses'] }), entry('owns'));
  const head = list(
    entry('uses', { definition: 'Clearer wording of uses.', alternativeIris: ['https://kit.test/#uses', 'https://kit.test/#use'] }),
    entry('owns', { status: 'retired', replacedBy: 'governs', retirementReason: 'Folded into governs.' }),
    entry('governs'));
  assert.deepEqual(diff(base, head), []);
});

test('B11: name, IRI and direction never change in place', () => {
  has(diff(list(entry('uses')), list(entry('uses', { impact: 'none' }))), 'uses: impact cannot change');
  has(diff(list(entry('uses')), list({ ...entry('uses'), iri: NS + 'uses2' })), 'uses: iri cannot change');
  has(diff(list(entry('uses')), list({ ...entry('used'), iri: NS + 'uses' })), 'uses: name cannot change');
  has(diff(list(entry('uses', { alternativeIris: ['https://kit.test/#u'] })), list(entry('uses'))), 'alternative IRI https://kit.test/#u cannot be removed');
});

test('B11: a retired entry never becomes current again', () => {
  has(diff(list(entry('old', { status: 'retired' })), list(entry('old'))), 'old: a retired entry cannot become current again');
});

test('B18: retiring keeps the definition unchanged', () => {
  has(diff(list(entry('uses')), list(entry('uses', { status: 'retired', definition: 'Changed while retiring.' }))), 'uses: definition cannot change while the entry is retired');
});

test('B19: deleting an entry is refused, retired or not', () => {
  has(diff(list(entry('uses'), entry('owns')), list(entry('uses'))), 'owns: was deleted; retire it instead');
  has(diff(list(entry('old', { status: 'retired' })), list()), 'old: was deleted; retire it instead');
});

test('B21/B23: the test list may not share a name or IRI with the real list', () => {
  const real = list(entry('uses', { alternativeIris: ['https://kit.test/#u'] }));
  assert.deepEqual(checkOverlap(real, list(entry('example-forward'))), []);
  const problems = checkOverlap(real, list(entry('Uses'), { ...entry('example-x'), iri: NS + 'uses' }, entry('example-y', { alternativeIris: ['https://kit.test/#u'] }))).map(formatProblem);
  has(problems, 'relationships/test-list.json: Uses: name is also in the real list');
  has(problems, `IRI ${NS}uses is also in the real list`);
  has(problems, 'IRI https://kit.test/#u is also in the real list');
});
```

### 2.2 Code

`compareLists(base, head, file)`:

```js
export function compareLists(base, head, file) {
  const problems = [];
  const byIri = new Map(head.relationships.filter((e) => text(e?.iri)).map((e) => [e.iri, e]));
  const byName = new Map(head.relationships.filter((e) => text(e?.name)).map((e) => [e.name, e]));
  for (const before of base.relationships) {
    if (!text(before?.iri)) continue;
    const at = text(before.name) ? before.name : before.iri;
    const add = (message) => problems.push(problem(file, at, message));
    const after = byIri.get(before.iri);
    if (!after) { add(byName.has(before.name) ? 'iri cannot change; retire the entry and add a new one' : 'was deleted; retire it instead'); continue; }
    for (const key of ['name', 'impact']) if (after[key] !== before[key]) add(`${key} cannot change; retire the entry and add a new one`);
    for (const alt of before.alternativeIris ?? []) if (!(after.alternativeIris ?? []).includes(alt)) add(`alternative IRI ${alt} cannot be removed`);
    if (before.status === 'retired' && after.status !== 'retired') add('a retired entry cannot become current again');
    if (before.status === 'current' && after.status === 'retired' && after.definition !== before.definition) add('definition cannot change while the entry is retired');
  }
  return problems;
}
```

`checkOverlap(real, test)` collects the real list's lower-cased names, plus its entry and alternative IRIs. For each test-list entry it reports, against `TEST_LIST_PATH` and the test entry's label:

- `name is also in the real list`;
- `IRI <iri> is also in the real list`, for its own IRI and for each of its alternative IRIs that is in the real set.

Commit: `feat: compare relationship lists with their base`

---

## Task 3: The relationships check command (B7–B11, B19, B21, B23, Q1, Q3)

### 3.1 `test/relationships-check.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { checkRelationships, formatProblem } from '../src/relationships.mjs';
import { runRelationshipsCheck } from '../src/cli.mjs';

const NS = 'https://example.test/division#';
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `Meaning of ${name} in full.`, impact: 'both', status: 'current', ...extra });
const list = (...relationships) => JSON.stringify({ schemaVersion: 1, relationships }, null, 2) + '\n';
const core = `@prefix : <${NS}> . @prefix owl: <http://www.w3.org/2002/07/owl#> .\n:StaffId a owl:Class .\n`;
const files = (extra = {}) => new Map(Object.entries({ 'division.json': JSON.stringify({ namespace: NS, stewards: ['steward-one'] }), 'core/ontology.ttl': core, 'sources.json': '{"sources":[]}', ...extra }));
const reader = (map) => (path) => map.get(path) ?? null;
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8' }).trim();

function repo(map) {
  const root = mkdtempSync(join(tmpdir(), 'relationships-check-'));
  git(root, 'init', '-q', '-b', 'main');
  for (const [path, content] of map) { mkdirSync(dirname(join(root, path)), { recursive: true }); writeFileSync(join(root, path), content); }
  git(root, 'add', '-A'); git(root, '-c', 'user.name=T', '-c', 'user.email=t@example.invalid', 'commit', '-q', '-m', 'base');
  return root;
}

test('no lists means no problems', () => assert.deepEqual(checkRelationships({ readHead: reader(files()) }), []));

test('head-only checks both lists and their overlap', () => {
  const problems = checkRelationships({ readHead: reader(files({
    'relationships/master-list.json': list(entry('uses'), entry('StaffId')),
    'relationships/test-list.json': list(entry('uses')) })) }).map(formatProblem);
  assert.ok(problems.includes('relationships/master-list.json: StaffId: iri is a core ontology term'), problems);
  assert.ok(problems.includes('relationships/test-list.json: uses: name is also in the real list'), problems);
});

test('with a base reader, deletions are refused in either list (B19, B23)', () => {
  const base = files({ 'relationships/master-list.json': list(entry('uses')), 'relationships/test-list.json': list(entry('example-a')) });
  const head = files({ 'relationships/master-list.json': list(), 'relationships/test-list.json': list() });
  const problems = checkRelationships({ readHead: reader(head), readBase: reader(base) }).map(formatProblem);
  assert.deepEqual(problems.sort(), ['relationships/master-list.json: uses: was deleted; retire it instead', 'relationships/test-list.json: example-a: was deleted; retire it instead']);
});

test('without a base reader, rewriting IRIs is not compared (initialisation, ADR 0055)', () => {
  assert.deepEqual(checkRelationships({ readHead: reader(files({ 'relationships/master-list.json': list(entry('uses')) })) }), []);
});

test('an unusable list reports one problem and does not crash', () => {
  const problems = checkRelationships({ readHead: reader(files({ 'relationships/master-list.json': '{' })), readBase: reader(files({ 'relationships/master-list.json': list(entry('uses')) })) }).map(formatProblem);
  assert.deepEqual(problems, ['relationships/master-list.json: list: is not valid JSON']);
});

test('runRelationshipsCheck reads the working tree and a base ref, and never writes (Q3)', () => {
  const root = repo(files({ 'relationships/master-list.json': list(entry('uses')) }));
  try {
    writeFileSync(join(root, 'relationships/master-list.json'), list());
    const before = git(root, 'status', '--porcelain');
    assert.deepEqual(runRelationshipsCheck({ root }), []);
    assert.deepEqual(runRelationshipsCheck({ root, base: 'main' }).map(formatProblem), ['relationships/master-list.json: uses: was deleted; retire it instead']);
    assert.equal(git(root, 'status', '--porcelain'), before);
    assert.throws(() => runRelationshipsCheck({ root, base: 'no-such-ref' }), /unknown base ref no-such-ref/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('the CLI exits 1 with each problem, or prints ok', () => {
  const root = repo(files({ 'relationships/master-list.json': list(entry('uses', { impact: 'often' })) }));
  try {
    const cli = join(import.meta.dirname, '../src/cli.mjs');
    let failure;
    try { execFileSync('node', [cli, 'relationships', 'check'], { cwd: root, encoding: 'utf8', stdio: 'pipe' }); } catch (error) { failure = error; }
    assert.equal(failure.status, 1);
    assert.match(failure.stderr, /relationships\/master-list\.json: uses: impact must be one of/);
    writeFileSync(join(root, 'relationships/master-list.json'), list(entry('uses')));
    assert.equal(execFileSync('node', [cli, 'relationships', 'check'], { cwd: root, encoding: 'utf8' }).trim(), 'relationships: ok');
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('Q1: 1,000 entries and a test list are checked within 30 seconds', () => {
  const many = Array.from({ length: 1000 }, (_, i) => entry(`rel-${i}`, { alternativeIris: [`https://kit.test/#r${i}`] }));
  const started = performance.now();
  const problems = checkRelationships({ readHead: reader(files({ 'relationships/master-list.json': list(...many), 'relationships/test-list.json': list(entry('example-a')) })),
    readBase: reader(files({ 'relationships/master-list.json': list(...many) })) });
  assert.deepEqual(problems, []);
  assert.ok(performance.now() - started < 30000);
});
```

### 3.2 `checkRelationships` in `src/relationships.mjs`

```js
import { parseTurtle } from './rdf.mjs';

export function checkRelationships({ readHead, readBase = null }) {
  const problems = [];
  const { namespace } = JSON.parse(readHead('division.json'));
  const coreText = readHead('core/ontology.ttl');
  const coreIris = new Set(coreText ? parseTurtle(coreText, namespace).map((q) => q.subject.value) : []);
  const lists = new Map();
  for (const file of [RELATIONSHIP_LIST_PATH, TEST_LIST_PATH]) {
    const raw = readHead(file);
    if (raw === null) continue;
    const parsed = parseList(raw, file);
    problems.push(...parsed.problems);
    if (!parsed.list) continue;
    lists.set(file, parsed.list);
    problems.push(...validateList(parsed.list, { file, namespace, coreIris }));
    const baseRaw = readBase ? readBase(file) : null;
    const base = baseRaw === null ? null : parseList(baseRaw, file).list;
    if (base) problems.push(...compareLists(base, parsed.list, file));
  }
  if (lists.has(RELATIONSHIP_LIST_PATH) && lists.has(TEST_LIST_PATH)) problems.push(...checkOverlap(lists.get(RELATIONSHIP_LIST_PATH), lists.get(TEST_LIST_PATH)));
  return problems;
}
```

Task 8 extends this with registered declarations.

### 3.3 `src/cli.mjs`

- `export function runRelationshipsCheck({ root, base = null })`:
  - `readHead(path)` returns `readFileSync(join(root, path), 'utf8')`, or null when the file does not exist.
  - When `base` is given, resolve it with `git rev-parse --verify --quiet <base>^{commit}` in `root`. If that fails, throw `new Error('unknown base ref <base>')`. Then `readBase(path)` is `readAtCommit(root, sha, path)` from `./c4/git.mjs`.
  - Return `checkRelationships({ readHead, readBase })`.
- `export function runRelationshipsCli(argv, { root })` accepts exactly `['check']` or `['check', '--base', ref]`, and throws `usage: node src/cli.mjs relationships check [--base <ref>]` otherwise. It returns `{ problems }`.
- In the `if (process.argv[1] …)` block, when `process.argv[2] === 'relationships'`:
  - with problems, write each `formatProblem(p)` line to stderr and set `process.exitCode = 1`;
  - otherwise print `relationships: ok`;
  - on a thrown error, print `relationships: <message>` and exit 1.
- In `runCli`, for `command === 'check'` only, after `checkOutputs(...)`, run `runRelationshipsCheck({ root })`. If it returns problems, throw `new Error(['relationship lists have problems:', ...problems.map(formatProblem)].join('\n'))`.

Commit: `feat: add the relationships check command`

---

## Task 4: Starter set, test list and format documentation (B1, B2, B12, B21)

### 4.1 `relationships/master-list.json`

The definitions below are the developer's drafts for steward approval in the build pull request (B12). The impacts and alternative IRIs are fixed. Write the file as pretty-printed JSON with two-space indentation and a final newline.

```json
{
  "schemaVersion": 1,
  "relationships": [
    {
      "name": "contains",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#contains",
      "definition": "A whole-to-part relationship: the object is a component, member or section of the subject and exists as part of it.",
      "impact": "subject-to-object",
      "status": "current",
      "alternativeIris": ["https://ontology-kit.dev/schema#contains"]
    },
    {
      "name": "communicates-with",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#communicates-with",
      "definition": "A runtime interaction: while both are operating, the subject sends data, messages or calls to the object, or receives them from it.",
      "impact": "both",
      "status": "current",
      "alternativeIris": ["https://ontology-kit.dev/schema#communicates-with"]
    },
    {
      "name": "depends-on",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#depends-on",
      "definition": "A hard requirement: the subject cannot work as intended unless the object is present and behaves as expected. If the object is missing or changes, the subject fails or must change too.",
      "impact": "object-to-subject",
      "status": "current"
    },
    {
      "name": "uses",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#uses",
      "definition": "An optional aid: the subject draws on the object in its own work but can still work as intended without it, for example by using another tool or source instead. Use depends-on when the subject cannot work without the object.",
      "impact": "object-to-subject",
      "status": "current"
    },
    {
      "name": "implements",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#implements",
      "definition": "A realisation: the subject puts into effect the requirement, policy, standard or design that the object describes.",
      "impact": "object-to-subject",
      "status": "current"
    },
    {
      "name": "governs",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#governs",
      "definition": "An authority: the subject sets rules, policy or decisions that the object must follow.",
      "impact": "subject-to-object",
      "status": "current"
    },
    {
      "name": "owns",
      "iri": "https://github.com/jamiemitchellconsultants/division-ontology#owns",
      "definition": "Accountability: the subject, a person, team or organisation, is answerable for the object's upkeep and for decisions about it.",
      "impact": "none",
      "status": "current"
    }
  ]
}
```

### 4.2 `relationships/test-list.json`

There are six entries, all with IRIs under the division namespace followed by their name, and definitions that begin "Test relationship for consumers' acceptance runs:":

| Name | Impact | Status | Extra |
| --- | --- | --- | --- |
| `example-forward` | `subject-to-object` | `current` | |
| `example-backward` | `object-to-subject` | `current` | |
| `example-both` | `both` | `current` | `alternativeIris: ["https://example.test/relationships#both"]` |
| `example-none` | `none` | `current` | |
| `example-old` | `both` | `retired` | `replacedBy: "example-forward"`, `retirementReason: "Replaced in the test list to exercise retirement."` |
| `example-gone` | `none` | `retired` | |

### 4.3 `docs/relationships.md` (first part)

Start the file with `# Relationship master list`, then add these sections in plain Markdown, with every rule in text (Q6):

- **Location.** The real list is `relationships/master-list.json`, and the test list is `relationships/test-list.json`. Read either one at a commit with `GET /repos/<owner>/<repo>/contents/<path>?ref=<commit>`. A 404 means the division has no list at that commit, which is not the same as an empty list (B1).
- **Format and versions.** Describe the JSON from ADR 0053 and every field. `schemaVersion` is 1. Adding an optional field keeps the version. Removing or renaming a field, or changing what a value means, raises it. Add a version history table with one row: 1, the first published format (B2).
- **Entries.** The name rule; the four impact directions and their meanings, copied from the top of `02-behaviours.md`; the two statuses; alternative IRIs; replacement and reason.
- **IRIs.** An entry's IRI is the division namespace followed by its name (ADR 0054). It never changes.

### 4.4 `test/relationships-files.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { IMPACTS } from '../src/relationships.mjs';
import { runRelationshipsCheck } from '../src/cli.mjs';

const read = (path) => JSON.parse(readFileSync(path, 'utf8'));

test('the repository lists pass their own checks', () => assert.deepEqual(runRelationshipsCheck({ root: '.' }), []));

test('B12: the starter set is exactly the reviewed seven', () => {
  const { relationships } = read('relationships/master-list.json');
  assert.deepEqual(relationships.map((e) => [e.name, e.impact, e.alternativeIris ?? [], e.status]), [
    ['contains', 'subject-to-object', ['https://ontology-kit.dev/schema#contains'], 'current'],
    ['communicates-with', 'both', ['https://ontology-kit.dev/schema#communicates-with'], 'current'],
    ['depends-on', 'object-to-subject', [], 'current'],
    ['uses', 'object-to-subject', [], 'current'],
    ['implements', 'object-to-subject', [], 'current'],
    ['governs', 'subject-to-object', [], 'current'],
    ['owns', 'none', [], 'current']]);
});

test('B21: the test list covers every direction, an alternative and both kinds of retirement', () => {
  const { relationships } = read('relationships/test-list.json');
  const current = relationships.filter((e) => e.status === 'current');
  for (const impact of IMPACTS) assert.ok(current.some((e) => e.impact === impact), impact);
  assert.ok(current.some((e) => e.alternativeIris?.length));
  assert.ok(relationships.some((e) => e.status === 'retired' && e.replacedBy));
  assert.ok(relationships.some((e) => e.status === 'retired' && !e.replacedBy));
  assert.ok(relationships.every((e) => e.name.startsWith('example-')));
});

test('B1/B2: the format document names both paths and every direction', () => {
  const doc = readFileSync('docs/relationships.md', 'utf8');
  for (const text of ['relationships/master-list.json', 'relationships/test-list.json', '?ref=', 'schemaVersion', ...IMPACTS]) assert.ok(doc.includes(text), text);
});
```

Commit: `feat: publish the starter relationship list and test list`

---

## Task 5: CI relationships job (B13 feedback, Q2)

### 5.1 `.github/workflows/ci.yml`: add this job

```yaml
  relationships:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      - uses: actions/setup-node@v4
        with:
          node-version: 20
          cache: npm
      - run: npm ci --ignore-scripts
      - name: Check relationship lists
        env:
          BASE_SHA: ${{ github.event.pull_request.base.sha }}
        run: |
          if [ -n "$BASE_SHA" ]; then
            node src/cli.mjs relationships check --base "$BASE_SHA"
          else
            node src/cli.mjs relationships check
          fi
```

### 5.2 Add to `test/workflow.test.mjs`

```js
test('CI checks relationship lists against the pull request base, read-only and without secrets', () => {
  const text = readFileSync(join(import.meta.dirname, '../.github/workflows/ci.yml'), 'utf8');
  const ci = YAML.parse(text);
  assert.deepEqual(ci.permissions, { contents: 'read' });
  const job = ci.jobs.relationships;
  assert.equal(job.steps[0].with['fetch-depth'], 0);
  const run = job.steps.find((s) => s.name === 'Check relationship lists');
  assert.equal(run.env.BASE_SHA, '${{ github.event.pull_request.base.sha }}');
  assert.match(run.run, /relationships check --base "\$BASE_SHA"/);
  assert.ok(!JSON.stringify(job).includes('secrets.'));
});
```

Commit: `ci: check relationship lists on pull requests`

**I1 boundary:** run `npm test`, push, and wait for CI to go green. Post the increment handoff on #387 (`node scripts/feature.mjs handoff --feature 387 --body-file <file>`), naming I1 done, B1, B2, B7–B12, B19, B21 and B23, and I2 as next. Then stop.
