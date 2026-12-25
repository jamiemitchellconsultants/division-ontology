// Feature #387 acceptance: one check per behaviour (B1–B27) and per measurable quality attribute (Q1–Q6),
// driven through the commands and files a steward, supplier, consumer or division founder uses.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { withPilotFixture } from '../fixtures/c4/fixture-repos.mjs';
import { createFixtureDivision } from '../fixtures/onboarding/fixture-division.mjs';
import { runC4Cli } from '../../src/c4/cli.mjs';
import { runCli } from '../../src/cli.mjs';
import { evaluateMergePolicy, relationshipProblemsFor, RELATIONSHIP_GOVERNED } from '../../src/merge-policy.mjs';
import { loadDivision } from '../../src/division.mjs';
import { initDivision } from '../../scripts/init-division.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));
const CLI = join(repoRoot, 'src/cli.mjs');
const LIST = 'relationships/master-list.json';
const TEST_LIST = 'relationships/test-list.json';
const read = (path) => readFileSync(join(repoRoot, path), 'utf8');
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const json = (value) => JSON.stringify(value, null, 2) + '\n';
const template = loadDivision(repoRoot);
const NS = template.namespace;
const KIT = 'https://ontology-kit.dev/schema#';
const IMPACTS = ['subject-to-object', 'object-to-subject', 'both', 'none'];
const entry = (name, extra = {}) => ({ name, iri: NS + name, definition: `A test relationship called ${name}, used only in acceptance.`, impact: 'both', status: 'current', ...extra });

// A throwaway division repository holding this repository's governed files, committed on main as the base.
function division() {
  const root = mkdtempSync(join(tmpdir(), 'relationships-acceptance-'));
  for (const path of ['division.json', 'core/ontology.ttl', 'sources.json', 'dist/catalog.json', 'relationships']) cpSync(join(repoRoot, path), join(root, path), { recursive: true });
  git(root, 'init', '-q', '-b', 'main');
  git(root, 'add', '-A');
  git(root, '-c', 'user.name=Steward', '-c', 'user.email=steward@example.invalid', 'commit', '-q', '-m', 'base');
  const listOf = (path) => JSON.parse(readFileSync(join(root, path), 'utf8'));
  return {
    root,
    list: (path = LIST) => listOf(path),
    write: (path, value) => { mkdirSync(dirname(join(root, path)), { recursive: true }); writeFileSync(join(root, path), typeof value === 'string' ? value : json(value)); },
    edit(path, change) { const list = listOf(path); change(list.relationships, list); this.write(path, list); },
    commit: (message) => { git(root, 'add', '-A'); git(root, '-c', 'user.name=Steward', '-c', 'user.email=steward@example.invalid', 'commit', '-q', '-m', message); return git(root, 'rev-parse', 'HEAD'); },
    status: () => git(root, 'status', '--porcelain'),
    cleanup: () => rmSync(root, { recursive: true, force: true }),
  };
}

// The relationships command exactly as a steward or the CI job runs it.
function check(root, base) {
  const result = spawnSync(process.execPath, [CLI, 'relationships', 'check', ...(base ? ['--base', base] : [])], { cwd: root, encoding: 'utf8' });
  return { code: result.status, out: (result.stdout + result.stderr).trim() };
}

function refused(result, ...lines) {
  assert.equal(result.code, 1, result.out);
  for (const line of lines) assert.ok(result.out.includes(line), `expected "${line}" in:\n${result.out}`);
}

function withDivision(run) {
  const d = division();
  try { return run(d); } finally { d.cleanup(); }
}

// The impact command (Node packager and .NET engine) on the pilot fixture, returning paths.json.
async function paths(f, catalogCommit) {
  const output = join(dirname(f.outputDir), `out-${createHash('sha1').update(String(Math.random())).digest('hex').slice(0, 8)}`);
  const args = ['paths', '--catalog-commit', catalogCommit, '--registry-commit', f.registryCommit,
    ...[...f.checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`]), '--output', output, '--start', `fixture/Alpha=${f.keys.alphaSystem.nodeIri}`];
  const errors = [];
  const code = await runC4Cli(args, { cwd: f.divisionRoot, stdout: { write() {} }, stderr: { write: (text) => errors.push(text) } });
  return code === 0 ? JSON.parse(readFileSync(join(output, 'paths.json'), 'utf8')) : { failed: errors.join('').trim() };
}

const DIV = 'https://example.test/division#';
const fixtureEntry = (name, impact, extra = {}) => ({ name, iri: DIV + name, definition: `Fixture relationship ${name}.`, impact, status: 'current', ...extra });
const gaps = (result, code) => result.gaps.filter((gap) => gap.code === code);
const steps = (result) => result.paths.flatMap((path) => path.steps).filter((step) => step.type === 'assertion');

async function fixtureDivision(f, { list, alphaDeclaration, granted } = {}) {
  f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
  const manifest = JSON.parse(f.readDivision('sources.json'));
  manifest.sources = manifest.sources.filter((s) => s.id !== 'fixture/Beta' || granted === undefined)
    .map(({ relationshipNames, ...s }) => (s.id === 'fixture/Alpha' && alphaDeclaration ? { ...s, relationshipNames: alphaDeclaration } : s));
  f.writeDivision('sources.json', JSON.stringify(manifest));
  if (list) f.writeDivision(LIST, JSON.stringify({ schemaVersion: 1, relationships: list }));
  if (granted !== undefined) {
    f.writeSource('fixture/Beta', '.division-relationships.json', granted);
    const commit = f.commitSource('fixture/Beta', 'declare');
    const catalog = JSON.parse(f.readDivision('dist/catalog.json'));
    catalog.sources = catalog.sources.map((s) => (s.id === 'fixture/Beta' ? { ...s, origin: 'granted', commit } : s));
    f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
  }
  return f.publishDivision('fixture division');
}

// ---------- Outcome 1: consumers can find, pin and read the list ----------

test('B1: the list is read at a commit from its documented path, and is absent before it was published', () => {
  const head = git(repoRoot, 'rev-parse', 'HEAD');
  const atCommit = git(repoRoot, 'show', `${head}:${LIST}`);
  assert.equal(JSON.parse(atCommit).schemaVersion, 1);
  assert.ok(read('docs/relationships.md').includes(LIST));
  const added = git(repoRoot, 'log', '--diff-filter=A', '--format=%H', '--', LIST).split('\n').at(-1);
  assert.ok(added, 'the commit that published the list is in the history');
  const before = spawnSync('git', ['cat-file', '-e', `${added}~1:${LIST}`], { cwd: repoRoot });
  assert.notEqual(before.status, 0, 'before publication the path does not exist ("no list", not an empty list)');
});

test('B2: the format documentation covers every field, the rules and the version', () => {
  const doc = read('docs/relationships.md');
  for (const field of ['schemaVersion', 'relationships', 'name', 'iri', 'definition', 'impact', 'status', 'alternativeIris', 'replacedBy', 'retirementReason']) assert.ok(doc.includes(`| \`${field}\` |`), field);
  for (const text of ['starts with a letter', 'at most 64 characters', ...IMPACTS.map((i) => `\`${i}\``), '`current`', '`retired`', '## Resolution', '## Format and versions', '| 1 |']) assert.ok(doc.includes(text), text);
});

test('B3: the impact command reads the published list at the catalog commit and identifies it', async () => withPilotFixture(async (f) => {
  const none = await paths(f, f.catalogCommit);
  assert.equal(gaps(none, 'no-relationship-master-list').length, 1, 'with no list the previous behaviour applies');
  const commit = await fixtureDivision(f, { list: [fixtureEntry('contains', 'subject-to-object', { alternativeIris: [KIT + 'contains'] }), fixtureEntry('communicates-with', 'both', { alternativeIris: [KIT + 'communicates-with'] })] });
  const listed = await paths(f, commit);
  assert.deepEqual(listed.masterList, { status: 'listed', catalogCommit: commit, sha256: createHash('sha256').update(f.readDivision(LIST)).digest('hex') });
  f.writeDivision(LIST, JSON.stringify({ schemaVersion: 1, relationships: [{ iri: DIV + 'x', impact: 'sometimes' }] }));
  const invalid = await paths(f, f.commitDivision('invalid list'));
  assert.match(invalid.failed ?? '', /invalid relationship master list/);
}));

test('B4: the lists and declarations never change the generated catalog', async () => {
  const d = createFixtureDivision();
  const dist = () => ['dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq'].map((p) => readFileSync(join(d.root, p)));
  try {
    d.addSource('fixture/a'); d.register('fixture/a');
    await runCli(['build'], { root: d.root, grantProvider: null });
    const plain = dist();
    cpSync(join(repoRoot, 'relationships'), join(d.root, 'relationships'), { recursive: true });
    const manifest = JSON.parse(readFileSync(join(d.root, 'sources.json'), 'utf8'));
    manifest.sources[0].relationshipNames = [{ division: 'https://example.test/other#', namespace: 'https://a.example/rel#' }];
    writeFileSync(join(d.root, 'sources.json'), JSON.stringify(manifest));
    await runCli(['build'], { root: d.root, grantProvider: null });
    assert.deepEqual(dist(), plain);
    assert.ok(!readFileSync(join(d.root, 'dist/catalog.json'), 'utf8').includes('relationships'));
  } finally { d.cleanup(); }
});

test('B5: a claim resolves by IRI, alternative IRI or declared exact name, and nothing else', async () => withPilotFixture(async (f) => {
  const unlisted = (result) => gaps(result, 'unlisted-relationship').map((g) => g.relationship);
  const alternative = await paths(f, await fixtureDivision(f, { list: [fixtureEntry('contains', 'subject-to-object', { alternativeIris: [KIT + 'contains'] })] }));
  assert.ok(steps(alternative).length > 0 && !unlisted(alternative).includes(KIT + 'contains'), 'alternative IRI resolves');
  const names = [fixtureEntry('contains', 'subject-to-object'), fixtureEntry('communicates-with', 'none')];
  const declared = await paths(f, await fixtureDivision(f, { list: names, alphaDeclaration: [{ division: DIV, namespace: KIT }] }));
  assert.deepEqual(unlisted(declared), [], 'declared namespace plus exact name resolves');
  const undeclared = await paths(f, await fixtureDivision(f, { list: names, alphaDeclaration: null }));
  assert.ok(unlisted(undeclared).includes(KIT + 'contains'), 'a matching name alone never resolves');
  const otherDivision = await paths(f, await fixtureDivision(f, { list: names, alphaDeclaration: [{ division: 'https://other.test/division#', namespace: KIT }] }));
  assert.ok(unlisted(otherDivision).includes(KIT + 'contains'), 'a declaration for another division does not count');
  const wrongCase = await paths(f, await fixtureDivision(f, { list: [fixtureEntry('Contains', 'subject-to-object')], alphaDeclaration: [{ division: DIV, namespace: KIT }] }));
  assert.ok(unlisted(wrongCase).includes(KIT + 'contains'), 'names match case-sensitively');
}));

test('B6: declarations are validated, and an invalid one is reported and ignored', async () => {
  withDivision((d) => {
    const manifest = JSON.parse(readFileSync(join(d.root, 'sources.json'), 'utf8'));
    d.write('sources.json', json({ ...manifest, sources: [{ id: 'owner/repo', url: 'https://github.com/owner/repo.git', namespace: 'https://repo.example/#', ontologyPath: 'ontology.ttl', relationshipNames: [{ division: NS, namespace: NS }] }] }));
    refused(check(d.root), 'sources.json (owner/repo): relationshipNames 1: namespace must not be the core namespace');
    d.write('sources.json', json({ ...manifest, sources: [{ id: 'owner/repo', url: 'https://github.com/owner/repo.git', namespace: 'https://repo.example/#', ontologyPath: 'ontology.ttl' }] }));
    assert.equal(check(d.root).code, 0, 'a source without a declaration stays valid');
  });
  await withPilotFixture(async (f) => {
    const list = [fixtureEntry('contains', 'subject-to-object'), fixtureEntry('communicates-with', 'both')];
    const valid = await paths(f, await fixtureDivision(f, { list, granted: JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: KIT }] }) }));
    assert.deepEqual(gaps(valid, 'invalid-relationship-declaration'), []);
    const invalid = await paths(f, await fixtureDivision(f, { list, granted: '{ not json' }));
    assert.deepEqual(gaps(invalid, 'invalid-relationship-declaration').map((g) => g.sourceId), ['fixture/Beta']);
  });
});

// ---------- Outcome 2: every relationship is complete and unambiguous ----------

test('B7: an incomplete entry is refused, naming the entry and the problem', () => withDivision((d) => {
  d.edit(LIST, (r) => r.push({ name: 'partial', iri: NS + 'partial', impact: 'sometimes', status: 'maybe' }));
  refused(check(d.root, 'main'), `${LIST}: partial: has no definition`, `${LIST}: partial: impact must be one of`, `${LIST}: partial: status must be current or retired`);
}));

test('B8: names must follow the identifier rule', () => withDivision((d) => {
  const long = 'a'.repeat(65);
  d.edit(LIST, (r) => r.push(entry('1starts-with-digit'), { ...entry('x'), name: 'has space', iri: NS + 'has-space' }, entry(long)));
  const rule = 'name must start with a letter, use only letters, digits, hyphen and underscore, and be at most 64 characters';
  refused(check(d.root, 'main'), `1starts-with-digit: ${rule}`, `has space: ${rule}`, `${long}: ${rule}`);
}));

test('B9: names and IRIs are unique, alternatives are unambiguous, and IRIs sit under the namespace', () => withDivision((d) => {
  d.edit(LIST, (r) => r.push(
    { ...entry('Uses'), iri: NS + 'Uses' },
    entry('twin-a', { alternativeIris: ['https://other.example/#twin'] }),
    entry('twin-b', { alternativeIris: ['https://other.example/#twin', NS + 'uses-alt'] }),
    { ...entry('elsewhere'), iri: 'https://elsewhere.example/#elsewhere' },
    entry('pointer', { alternativeIris: [NS + 'depends-on'] })));
  refused(check(d.root, 'main'), 'Uses: name duplicates uses ignoring case', 'alternative IRI https://other.example/#twin is also on twin-a',
    `alternative IRI ${NS}uses-alt is under the division namespace`, 'elsewhere: iri must be under the division namespace');
  const core = read('core/ontology.ttl').match(/^:(\w+) a owl:Class/m)?.[1];
  assert.ok(core, 'core has a class');
  withDivision((e) => {
    e.edit(LIST, (r) => r.push(entry(core)));
    refused(check(e.root, 'main'), `${core}: iri is a core ontology term`);
  });
}));

test('B10: a definition must say more than the name', () => withDivision((d) => {
  d.edit(LIST, (r) => r.push(entry('part-of', { definition: 'Part_Of' }), entry('empty-one', { definition: '' })));
  refused(check(d.root, 'main'), 'part-of: definition must say more than the name', 'empty-one: has no definition');
}));

test('B11: only definition wording changes in place, and alternatives may only be added', () => {
  withDivision((d) => {
    d.edit(LIST, (r) => {
      r.find((e) => e.name === 'uses').definition += ' Reworded.';
      r.find((e) => e.name === 'depends-on').alternativeIris = ['https://other.example/#depends'];
      const governs = r.find((e) => e.name === 'governs'); governs.status = 'retired';
    });
    assert.deepEqual(check(d.root, 'main'), { code: 0, out: 'relationships: ok' }, 'rewording, adding an alternative and retiring pass');
  });
  withDivision((d) => {
    d.edit(LIST, (r) => {
      r.find((e) => e.name === 'owns').impact = 'both';
      r.find((e) => e.name === 'contains').alternativeIris = [];
      r.find((e) => e.name === 'implements').name = 'realises';
    });
    refused(check(d.root, 'main'), 'owns: impact cannot change', `contains: alternative IRI ${KIT}contains cannot be removed`, 'implements: name cannot change');
  });
  withDivision((d) => {
    d.edit(LIST, (r) => { r.find((e) => e.name === 'governs').status = 'retired'; });
    d.commit('retire governs');
    d.edit(LIST, (r) => { r.find((e) => e.name === 'governs').status = 'current'; });
    refused(check(d.root, 'HEAD'), 'governs: a retired entry cannot become current again');
  });
});

test('B12: the starter set is published with its fixed directions and kit alternatives', () => {
  const list = JSON.parse(read(LIST));
  const expected = { contains: ['subject-to-object', [KIT + 'contains']], 'communicates-with': ['both', [KIT + 'communicates-with']], 'depends-on': ['object-to-subject', []],
    uses: ['object-to-subject', []], implements: ['object-to-subject', []], governs: ['subject-to-object', []], owns: ['none', []] };
  assert.deepEqual(Object.fromEntries(list.relationships.map((e) => [e.name, [e.impact, e.alternativeIris ?? []]])), expected);
  for (const e of list.relationships) { assert.equal(e.status, 'current', e.name); assert.ok(e.definition.length > 20, e.name); assert.equal(e.iri, NS + e.name); }
  assert.deepEqual(check(repoRoot), { code: 0, out: 'relationships: ok' });
});

// ---------- Outcome 3: a supplier can propose a relationship and follow it ----------

test('B13: a proposal branch is checked by the CI job and judged by the trusted merge policy', () => withDivision((d) => {
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /^on:\n {2}pull_request:/m);
  assert.match(ci, /relationships:[\s\S]*?node src\/cli\.mjs relationships check --base "\$BASE_SHA"/);
  assert.match(read('.github/workflows/merge-policy.yml'), /pull_request_target:/);
  const base = new Map([LIST, TEST_LIST, 'division.json', 'core/ontology.ttl', 'sources.json', 'dist/catalog.json'].map((p) => [p, readFileSync(join(d.root, p), 'utf8')]));
  d.edit(LIST, (r) => r.push(entry('cites', { definition: 'cites' })));
  const head = new Map([...base, [LIST, readFileSync(join(d.root, LIST), 'utf8')]]);
  refused(check(d.root, 'main'), 'cites: definition must say more than the name');
  const problems = relationshipProblemsFor({ changedPaths: [LIST], readHead: (p) => head.get(p) ?? null, readBase: (p) => base.get(p) ?? null });
  assert.deepEqual(problems.map((p) => `${p.entry}: ${p.message}`), ['cites: definition must say more than the name']);
}));

test('B14: the proposal guidance asks why, for an example and a near-match, and warns it is public', () => {
  const pr = read('.github/pull_request_template.md');
  for (const text of ['## Relationship proposal', 'Why no current entry fits', 'Example claim, in general terms', 'Near-match considered', 'public', 'private evidence']) assert.ok(pr.includes(text), text);
  assert.ok(read('docs/relationships.md').includes('an invented example is fine'));
});

const sha = 'a'.repeat(40);
const review = (login, state = 'APPROVED', commit = sha, id = 1) => ({ id, state, commit_id: commit, user: { login } });
const decide = (stewards, reviews, problems = []) => evaluateMergePolicy({ changedPaths: [LIST], classification: { mode: 'review', reasons: [] }, reviews, headSha: sha, stewardLogins: stewards, relationshipProblems: problems }).allowed;

test('B15: a list change merges only with a current steward approval and no change request', () => {
  const [steward, other] = template.stewards;
  assert.equal(decide(template.stewards, []), false, 'no approval');
  assert.equal(decide(template.stewards, [review('someone-else')]), false, 'not a steward');
  assert.equal(decide(template.stewards, [review(steward, 'APPROVED', 'b'.repeat(40))]), false, 'stale approval');
  assert.equal(decide(template.stewards, [review(steward)]), true, 'current steward approval');
  assert.equal(decide(template.stewards, [review(steward), review(other, 'CHANGES_REQUESTED', sha, 2)]), false, 'a steward requested changes');
  assert.equal(decide(template.stewards, [review(steward)], [{ file: LIST, entry: 'x', message: 'has no definition' }]), false, 'problems block an approved head');
  const owners = read('.github/CODEOWNERS').split('\n').find((l) => l.startsWith('/relationships/'));
  assert.deepEqual(owners.split(/\s+/).slice(1).sort(), template.stewards.map((s) => '@' + s).sort(), 'before automation, code owners are the stewards');
});

test('B16: the pull request state is the proposal status, and a closing steward gives the reason', () => {
  const governance = read('GOVERNANCE.md');
  for (const text of ['open means pending', 'merged means accepted', 'closed without merging means rejected', 'reason']) assert.ok(governance.includes(text), text);
  for (const text of ['open: pending', 'merged: accepted', 'closed without merging: rejected']) assert.ok(read('docs/relationships.md').includes(text), text);
});

test('B17: review guidance declines inverses and synonyms of current entries', () => {
  const governance = read('GOVERNANCE.md');
  for (const text of ['inverse', 'synonym']) assert.ok(governance.includes(text), text);
  assert.ok(read('docs/relationships.md').includes('subject and object swapped'));
});

// ---------- Outcome 4: retiring never breaks a pinned reader, and consumers can rehearse ----------

test('B18: an entry is retired in place, and the earlier commit still shows it current', () => withDivision((d) => {
  d.edit(LIST, (r) => Object.assign(r.find((e) => e.name === 'uses'), { status: 'retired', replacedBy: 'depends-on', retirementReason: 'Acceptance retirement.' }));
  assert.equal(check(d.root, 'main').code, 0, check(d.root, 'main').out);
  d.commit('retire uses');
  const now = d.list().relationships.find((e) => e.name === 'uses');
  const then = JSON.parse(git(d.root, 'show', `main~1:${LIST}`)).relationships.find((e) => e.name === 'uses');
  assert.equal(now.status, 'retired');
  assert.equal(then.status, 'current');
  for (const key of ['name', 'iri', 'definition', 'impact']) assert.equal(now[key], then[key], key);
}));

test('B19: deletion, reuse of a retired name or IRI, and bad replacements are refused', () => {
  withDivision((d) => {
    d.edit(LIST, (r) => { r.splice(r.findIndex((e) => e.name === 'owns'), 1); });
    refused(check(d.root, 'main'), 'owns: was deleted; retire it instead');
  });
  withDivision((d) => {
    d.edit(LIST, (r) => { r.find((e) => e.name === 'governs').status = 'retired'; });
    d.commit('retire governs');
    d.edit(LIST, (r) => r.push({ ...entry('Governs'), iri: NS + 'Governs' }, entry('lead', { status: 'retired', replacedBy: 'governs' }), entry('led', { status: 'retired', replacedBy: 'missing' })));
    refused(check(d.root, 'HEAD'), 'Governs: name duplicates governs ignoring case', 'lead: replacement governs is retired', 'led: replacement missing is not in the list');
  });
});

test('B20: a retired relationship is still followed, with one retired-relationship gap', async () => withPilotFixture(async (f) => {
  const commit = await fixtureDivision(f, { list: [
    fixtureEntry('contains', 'subject-to-object', { status: 'retired', alternativeIris: [KIT + 'contains'], replacedBy: 'has-part' }),
    fixtureEntry('has-part', 'subject-to-object'),
    fixtureEntry('communicates-with', 'none', { alternativeIris: [KIT + 'communicates-with'] })] });
  const result = await paths(f, commit);
  assert.ok(steps(result).length > 0, 'the retired direction is still followed');
  const [gap, ...more] = gaps(result, 'retired-relationship');
  assert.equal(more.length, 0);
  assert.equal(gap.relationship, DIV + 'contains');
  assert.equal(gap.replacedBy, 'has-part');
  assert.ok(gap.assertions >= 1 && gap.nodes.length >= 1);
  assert.match(gap.reason, /retired/);
  assert.ok(read('docs/relationships.md').includes('New claims must not use a retired entry'));
}));

test('B21: the test list is published apart, covers every case, and never overlaps the real list', () => {
  const testList = JSON.parse(read(TEST_LIST));
  const current = testList.relationships.filter((e) => e.status === 'current');
  for (const impact of IMPACTS) assert.ok(current.some((e) => e.impact === impact), impact);
  assert.ok(current.some((e) => (e.alternativeIris ?? []).length > 0), 'an alternative IRI');
  assert.ok(testList.relationships.some((e) => e.status === 'retired' && e.replacedBy), 'retired with a replacement');
  assert.ok(testList.relationships.some((e) => e.status === 'retired' && !e.replacedBy), 'retired without one');
  withDivision((d) => {
    d.edit(TEST_LIST, (r) => r.push(entry('Uses', { iri: NS + 'Uses' })));
    refused(check(d.root, 'main'), `${TEST_LIST}: Uses: name is also in the real list`);
  });
});

test('B22: the test list is never packaged as the division list', async () => withPilotFixture(async (f) => {
  f.writeDivision(TEST_LIST, read(TEST_LIST));
  const testOnly = await paths(f, f.commitDivision('test list only'));
  assert.equal(gaps(testOnly, 'no-relationship-master-list').length, 1);
  const both = await paths(f, await fixtureDivision(f, { list: [fixtureEntry('contains', 'both', { alternativeIris: [KIT + 'contains'] })] }));
  assert.equal(both.masterList.sha256, createHash('sha256').update(f.readDivision(LIST)).digest('hex'));
}));

test('B23: test list changes follow the same rules and the same steward approval', () => {
  assert.ok(RELATIONSHIP_GOVERNED.has(TEST_LIST));
  assert.equal(evaluateMergePolicy({ changedPaths: [TEST_LIST], classification: { mode: 'review', reasons: [] }, reviews: [], headSha: sha, stewardLogins: template.stewards }).allowed, false);
  withDivision((d) => {
    d.edit(TEST_LIST, (r) => { r.shift(); r.find((e) => e.name === 'example-both').impact = 'none'; r.push({ ...entry('Example-Old'), iri: NS + 'Example-Old' }); });
    const result = check(d.root, 'main');
    refused(result, 'was deleted; retire it instead', 'example-both: impact cannot change', 'Example-Old: name duplicates example-old ignoring case');
  });
});

// ---------- Outcome 5: a division made from the template stays free ----------

test('B24: nothing that runs, checks, tests or sets up this repository names a consuming tool', () => {
  const consumer = ['confluence', 'ontology', 'import'].join('-');
  const skip = new Set(['node_modules', 'bin', 'obj', '.git']);
  const offenders = [];
  const walk = (dir) => {
    for (const name of readdirSync(join(repoRoot, dir))) {
      if (skip.has(name)) continue;
      const path = join(dir, name);
      if (statSync(join(repoRoot, path)).isDirectory()) walk(path);
      else if (readFileSync(join(repoRoot, path)).toString('latin1').toLowerCase().includes(consumer)) offenders.push(path);
    }
  };
  for (const dir of ['src', 'scripts', 'runtime', '.github', 'test']) walk(dir);
  for (const doc of ['docs/agents-start-here.md', 'docs/automation-setup.md', 'docs/relationships.md']) if (read(doc).toLowerCase().includes(consumer)) offenders.push(doc);
  assert.deepEqual(offenders, []);
});

const TEMPLATE_FILES = ['core', 'links', 'relationships', 'sources.json', 'division.json', '.github/CODEOWNERS', 'narrative', 'Narrative.md', 'docs', 'dist', 'runtime/openapi', 'test/template.test.mjs', 'test/init-division.test.mjs'];
async function newDivision(extra) {
  const root = mkdtempSync(join(tmpdir(), 'relationships-new-division-'));
  for (const path of TEMPLATE_FILES) cpSync(join(repoRoot, path), join(root, path), { recursive: true });
  await initDivision(['--namespace', 'https://example.test/sales#', '--steward', 'sales-steward', ...extra], { root });
  git(root, 'init', '-q', '-b', 'main'); git(root, 'add', '-A');
  git(root, '-c', 'user.name=Founder', '-c', 'user.email=founder@example.invalid', 'commit', '-q', '-m', 'initialise division');
  return root;
}

test('B25: a new division keeps the starter set or starts empty, and its checks pass from the first commit', async () => {
  for (const [extra, size] of [[[], 7], [['--empty-relationship-list'], 0]]) {
    const root = await newDivision(extra);
    try {
      const list = JSON.parse(readFileSync(join(root, LIST), 'utf8'));
      assert.equal(list.relationships.length, size, extra.join(' ') || 'starter set');
      assert.ok(!readFileSync(join(root, LIST), 'utf8').includes(NS) && !readFileSync(join(root, TEST_LIST), 'utf8').includes(NS), 'both lists use the new namespace');
      assert.deepEqual(check(root), { code: 0, out: 'relationships: ok' });
      if (size) {
        list.relationships.pop();
        writeFileSync(join(root, LIST), json(list));
        refused(check(root, 'main'), 'was deleted; retire it instead');
      }
    } finally { rmSync(root, { recursive: true, force: true }); }
  }
  assert.ok(read('docs/agents-start-here.md').includes('Start with an empty relationship list'));
});

test('B26: a new division is governed by its own stewards, never this repository\'s', async () => {
  const root = await newDivision([]);
  try {
    const own = loadDivision(root).stewards;
    assert.deepEqual(own, ['sales-steward']);
    assert.match(readFileSync(join(root, '.github/CODEOWNERS'), 'utf8').split('\n').find((l) => l.startsWith('/relationships/')), / @sales-steward$/);
    for (const login of template.stewards) assert.equal(decide(own, [review(login)]), false, login);
    assert.equal(decide(own, [review('sales-steward')]), true);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('B27: consumers get one general contract that covers every item', () => {
  const doc = read('docs/relationships.md');
  const section = doc.slice(doc.indexOf('## For consumers'), doc.indexOf('\n## ', doc.indexOf('## For consumers') + 3));
  for (const link of ['#location', '#format-and-versions', '#resolution', '#declaring-relationship-names', '#entries', '#proposing-a-relationship']) assert.ok(section.includes(link), link);
  for (const text of [TEST_LIST, '.division-relationships.json', 'relationshipNames', 'updates this document in the same pull request']) assert.ok(doc.includes(text), text);
  assert.ok(read('README.md').includes('docs/relationships.md'));
});

// ---------- Quality attributes ----------

test('Q1: the check of 1,000 entries and a test list, with a base comparison, finishes within 30 seconds', () => withDivision((d) => {
  d.edit(LIST, (r) => { for (let i = 0; i < 993; i++) r.push(entry(`bulk-${i}`, { alternativeIris: [`https://kit.example/#bulk-${i}`] })); });
  d.commit('bulk base');
  d.edit(LIST, (r) => { r[10].definition += ' Reworded.'; });
  const started = performance.now();
  const result = check(d.root, 'HEAD');
  const seconds = (performance.now() - started) / 1000;
  assert.equal(d.list().relationships.length, 1000);
  assert.deepEqual(result, { code: 0, out: 'relationships: ok' });
  assert.ok(seconds < 30, `${seconds.toFixed(2)} s`);
}));

test('Q2: fork checks run read-only with no secrets, and the merge policy runs only default-branch code', () => {
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /^permissions:\n {2}contents: read$/m);
  const job = ci.slice(ci.indexOf('\n  relationships:'), ci.indexOf('\n  api-contract:'));
  assert.ok(!job.includes('secrets.') && !/permissions:/.test(job), 'the relationships job holds no secret and no extra permission');
  const policy = read('.github/workflows/merge-policy.yml');
  assert.match(policy, /^permissions:\n {2}contents: read\n {2}pull-requests: read$/m);
  assert.match(policy, /ref: \$\{\{ github\.event\.repository\.default_branch \}\}/);
  assert.match(policy, /npm ci --ignore-scripts/);
  for (const run of policy.matchAll(/run: (.+)/g)) assert.ok(!run[1].includes('_candidate'), `no step runs candidate code: ${run[1]}`);
  assert.ok(read('src/merge-policy.mjs').includes('application/vnd.github.raw+json'), 'candidate lists are fetched as data');
});

test('Q3: reading at a commit is byte-stable, and checking and building never rewrite the lists', async () => {
  const head = git(repoRoot, 'rev-parse', 'HEAD');
  const one = execFileSync('git', ['show', `${head}:${LIST}`], { cwd: repoRoot });
  const two = execFileSync('git', ['show', `${head}:${LIST}`], { cwd: repoRoot });
  assert.equal(createHash('sha256').update(one).digest('hex'), createHash('sha256').update(two).digest('hex'));
  const d = division();
  try {
    check(d.root); check(d.root, 'main');
    assert.equal(d.status(), '', 'checking leaves the working tree untouched');
  } finally { d.cleanup(); }
});

test('Q4: every published list passes the impact engine reader as it was before this feature', async () => {
  const added = git(repoRoot, 'log', '--diff-filter=A', '--format=%H', '--', LIST).split('\n').at(-1);
  const dir = mkdtempSync(join(tmpdir(), 'pre-feature-reader-'));
  try {
    for (const file of ['master-list.mjs', 'git.mjs']) writeFileSync(join(dir, file), git(repoRoot, 'show', `${added}~1:src/c4/${file}`));
    const { loadMasterList } = await import(pathToFileURL(join(dir, 'master-list.mjs')).href);
    await withPilotFixture(async (f) => {
      for (const path of [LIST, TEST_LIST]) {
        f.writeDivision(LIST, read(path));
        const catalogCommit = f.commitDivision(path);
        assert.equal(loadMasterList({ divisionRoot: f.divisionRoot, catalogCommit }).identity.status, 'listed', path);
      }
    });
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('Q5: the documentation says the list and proposals are public where suppliers start', () => {
  assert.match(read('docs/relationships.md'), /The pull request and its fork are public\./);
  assert.match(read('.github/pull_request_template.md'), /public/);
  assert.ok(!/private repository|private evidence is required/i.test(read('docs/relationships.md')));
});

test('Q6: the documentation is plain Markdown with every rule in text', () => {
  for (const path of ['docs/relationships.md', 'GOVERNANCE.md']) {
    const doc = read(path);
    assert.ok(!/!\[|<img|```mermaid|<svg/i.test(doc), path);
  }
});
