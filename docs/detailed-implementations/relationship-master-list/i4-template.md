# I4. Template freedom and neutrality: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/relationship-master-list/02-behaviours.md). Delivered here: B24 and B25.
- ADRs [0054](../../adr/0054-name-relationship-iris-after-the-division-namespace-and-the-name.md) and [0055](../../adr/0055-check-the-list-twice-untrusted-ci-for-feedback-trusted-merge-policy-to-merge.md) (initialisation).
- [Task overview](../../superpowers/plans/relationship-master-list/plan.md).

**Start:** I3 is done and its handoff is posted. Follow the same task routine as I1.

---

## Task 13: Initialisation rewrites and the empty-list setup (B25)

### 13.1 Add to `test/init-division.test.mjs`

Add `'relationships'` to the `copied` array. Then add:

```js
import { runRelationshipsCheck } from '../src/cli.mjs';

const lists = ['relationships/master-list.json', 'relationships/test-list.json'];
const entries = (root, path) => JSON.parse(readFileSync(join(root, path), 'utf8')).relationships;

test('B25: initialisation moves both lists to the new namespace and they pass their checks', async () => {
  const root = templateCopy();
  const template = loadDivision('.');
  try {
    await initDivision(args, { root });
    for (const path of lists) {
      const text = readFileSync(join(root, path), 'utf8');
      assert.ok(!text.includes(template.namespace), path);
      assert.ok(entries(root, path).every((e) => e.iri === namespace + e.name), path);
    }
    assert.equal(entries(root, 'relationships/master-list.json').length, 7);
    assert.deepEqual(runRelationshipsCheck({ root }), []);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('B25: the empty-list setup leaves a real list with no entries and keeps the test list', async () => {
  const root = templateCopy();
  try {
    await initDivision([...args, '--empty-relationship-list'], { root });
    assert.equal(readFileSync(join(root, 'relationships/master-list.json'), 'utf8'), '{\n  "schemaVersion": 1,\n  "relationships": []\n}\n');
    assert.equal(entries(root, 'relationships/test-list.json').length, 6);
    assert.deepEqual(runRelationshipsCheck({ root }), []);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('initialisation tolerates already-empty or missing lists (Review focus 5)', async () => {
  const root = templateCopy();
  try {
    writeFileSync(join(root, 'relationships/master-list.json'), '{"schemaVersion":1,"relationships":[]}\n');
    rmSync(join(root, 'relationships/test-list.json'));
    await initDivision(args, { root });
    assert.deepEqual(entries(root, 'relationships/master-list.json'), []);
    assert.ok(!existsSync(join(root, 'relationships/test-list.json')));
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('the setup guide offers the empty list and says to commit initialisation directly', () => {
  const guide = readFileSync('docs/agents-start-here.md', 'utf8');
  assert.ok(guide.includes('Start with an empty relationship list'));
  assert.ok(guide.includes('--empty-relationship-list'));
  assert.ok(guide.includes('Commit the initialisation directly; do not open it as a pull request.'));
});
```

`init-division` refuses a copy that already has sources, so a second run is not possible. "Idempotent" therefore means the rewrite never fails on lists that are empty or missing, which the third test covers.

### 13.2 `scripts/init-division.mjs`

- `parseArguments`: accept `--empty-relationship-list` as a flag that takes no value. Return `{ division, emptyRelationshipList }`, and let `initDivision` destructure it. Update `usage` to end with ` [--empty-relationship-list]`.
- After the `core/ontology.ttl` rewrite, for each of `RELATIONSHIP_LIST_PATH` and `TEST_LIST_PATH` (imported from `../src/relationships.mjs`) that exists, rewrite its text with `replaceAll(previous.namespace, division.namespace)`.
- When `emptyRelationshipList` is set, write `RELATIONSHIP_LIST_PATH` as `JSON.stringify({ schemaVersion: 1, relationships: [] }, null, 2) + '\n'`, creating the `relationships/` folder if it is missing.

### 13.3 `docs/agents-start-here.md`

- Add an optional-setup row: `| Start with an empty relationship list | The reviewed starter set of seven relationships is kept. |`.
- In step 3, add `[--empty-relationship-list]` to the `npm run init-division` command, with "only when that optional setup is accepted".
- In step 3's verification list, add: "Both files in `relationships/` use the recorded namespace, and `node src/cli.mjs relationships check` prints `relationships: ok`."
- Replace "commit only when the founder asks" with: "Commit only when the founder asks. Commit the initialisation directly; do not open it as a pull request."

Commit: `feat: initialise relationship lists for a new division`

---

## Task 14: Consumer-neutrality guard (B24)

### 14.1 `test/consumer-neutrality.test.mjs`

```js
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
```

Commit: `test: guard against consumer-specific code`

**I4 boundary:** run `npm test`, push, and check CI. Post the increment handoff naming I4 done, B24 and B25, and I5 as next. Then stop.
