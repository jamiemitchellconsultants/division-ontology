#!/usr/bin/env node
// Feature #478 acceptance on GitHub, with a temporary division and three temporary sources, all private and synthetic.
//
//   create   Creates <owner>/<prefix>-division from the template, and -ecommerce, -warehouse and -accounting, and pushes the
//            linked test data to them. It refuses to touch a repository that already exists.
//   run      Collects the graphs from GitHub, publishes dist/ through pull requests, checks every step, retires Warehouse,
//            deletes its repository, and checks again. Needs --delete-warehouse, because that deletion cannot be undone.
//   cleanup  Deletes the repositories that are left. Needs --yes.
//
// Usage: node test/acceptance/source-graphs-deployed-run.mjs create|run|cleanup --owner <login> --work <empty folder>
//          [--prefix source-graphs-acceptance] [--name "Your Name"] [--delete-warehouse] [--yes]
//
// Only repositories with this script's description are ever deleted. The run stops at the first miss. It has no GitHub Apps,
// so it builds and merges as a steward would by hand; the scheduled sync and automatic merging are not part of it.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { hostname, tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setup } from '../fixtures/representative/setup.mjs';
import { ask, checkAcrossSources, checkNothingLost, checkOneSource, queriesIn, readOriginal } from './source-graphs-answers.mjs';

const TEMPLATE = 'jamiemitchellconsultants/division-ontology';
const DESCRIPTION = 'Temporary: synthetic data for division-ontology #478 acceptance. Safe to delete.';
const NAMESPACE = 'https://example.test/source-graphs-acceptance/ontology#';
const NAMES = ['ecommerce', 'warehouse', 'accounting'];
const repoRoot = fileURLToPath(new URL('../../', import.meta.url));

const [mode, ...argv] = process.argv.slice(2);
const opts = { prefix: 'source-graphs-acceptance', name: process.env.USER ?? 'unknown' };
for (let i = 0; i < argv.length; i++) {
  if (['--delete-warehouse', '--yes'].includes(argv[i])) opts[argv[i].slice(2)] = true;
  else if (['--owner', '--work', '--prefix', '--name'].includes(argv[i]) && argv[i + 1]) opts[argv[i].slice(2)] = argv[++i];
  else throw new Error(`unknown or incomplete flag ${argv[i]}`);
}
if (!['create', 'run', 'cleanup'].includes(mode) || !opts.owner || !opts.work) throw new Error('usage: source-graphs-deployed-run.mjs create|run|cleanup --owner <login> --work <folder> [--prefix p] [--name n] [--delete-warehouse] [--yes]');

const work = resolve(opts.work), division = join(work, 'division');
const idOf = (name) => `${opts.owner}/${opts.prefix}-${name}`;
const sh = (command, args, cwd = work, env = {}) => execFileSync(command, args, { cwd, encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'], env: { ...process.env, ...env } }).trim();
const gh = (...args) => sh('gh', args);
const git = (cwd, ...args) => sh('git', ['-c', 'user.name=Acceptance', '-c', 'user.email=acceptance@example.invalid', ...args], cwd);
const json = (path) => JSON.parse(readFileSync(path, 'utf8'));
const write = (path, value) => writeFileSync(path, `${JSON.stringify(value, null, 2)}\n`);
const describe = (name) => { const found = spawnSync('gh', ['repo', 'view', idOf(name), '--json', 'description,visibility'], { encoding: 'utf8' }); return found.status === 0 ? JSON.parse(found.stdout) : null; };
const wait = (ms) => new Promise((done) => setTimeout(done, ms));

let step = 0;
const pass = (covers, text) => console.log(`${String(++step).padStart(2)}  pass  ${covers.padEnd(16)} ${text}`);

async function deleteRepository(name) {
  const found = describe(name);
  if (!found) return false;
  if (found.description !== DESCRIPTION || found.visibility !== 'PRIVATE') throw new Error(`${idOf(name)} is not one of this script's repositories; nothing was deleted`);
  gh('repo', 'delete', idOf(name), '--yes');
  for (let attempt = 0; describe(name) && attempt < 20; attempt++) await wait(1000);
  return true;
}

async function create() {
  for (const name of ['division', ...NAMES]) if (describe(name)) throw new Error(`${idOf(name)} already exists; nothing was created`);
  mkdirSync(work, { recursive: true });
  if (readdirSync(work).length) throw new Error('--work must be an empty folder');
  const linked = await setup(join(work, 'linked'), { profile: 'linked' });
  for (const name of NAMES) {
    const checkout = linked.checkouts.get(`fixture/${name}`);
    gh('repo', 'create', idOf(name), '--private', '--description', DESCRIPTION);
    git(checkout, 'remote', 'set-url', 'origin', `https://github.com/${idOf(name)}.git`);
    git(checkout, 'push', '-q', 'origin', 'HEAD:main');
    console.log(`created ${idOf(name)}`);
  }
  gh('repo', 'create', idOf('division'), '--private', '--template', TEMPLATE, '--description', DESCRIPTION);
  for (let attempt = 0; attempt < 30; attempt++) { if (spawnSync('gh', ['api', `repos/${idOf('division')}/commits/main`], { stdio: 'ignore' }).status === 0) break; await wait(2000); }
  // Without GitHub Apps these would only fail, the sync every two hours.
  for (const workflow of ['sync-catalog.yml', 'review-recheck.yml', 'pages.yml']) gh('api', '-X', 'PUT', `repos/${idOf('division')}/actions/workflows/${workflow}/disable`);
  gh('repo', 'clone', idOf('division'), division, '--', '-q');
  symlinkSync(join(repoRoot, 'node_modules'), join(division, 'node_modules'), 'dir');
  writeFileSync(join(division, '.git/info/exclude'), 'node_modules\n');
  sh(process.execPath, ['scripts/init-division.mjs', '--namespace', NAMESPACE, '--steward', opts.owner], division);
  // The test data, under the names it has on GitHub.
  const rename = (path) => JSON.parse(readFileSync(join(linked.divisionRoot, path), 'utf8').replaceAll(/fixture\/(ecommerce|warehouse|accounting)/g, (_, name) => idOf(name)).replaceAll(`https://github.com/${TEMPLATE}#`, NAMESPACE));
  writeFileSync(join(division, 'core/ontology.ttl'), `${readFileSync(join(division, 'core/ontology.ttl'), 'utf8')}\n:BusinessOrder a owl:Class ; rdfs:label "BusinessOrder" ; rdfs:comment "A request for goods made by a customer." .\n`);
  for (const path of ['sources.json', 'c4/mappings.json', 'c4/bindings.json', 'links/ecommerce.json', 'links/warehouse.json']) write(join(division, path), rename(path));
  git(division, 'add', '-A', '.', ':!dist');
  git(division, 'commit', '-qm', 'Initialise the acceptance division with three sources');
  git(division, 'push', '-q', 'origin', 'HEAD:main');
  git(division, 'checkout', '-q', '--', 'dist');
  console.log(`created ${idOf('division')}`);
}

/** Builds from GitHub, publishes dist/ through a generated-only pull request, and returns the published commit. */
function publish(title) {
  const node = (...args) => sh(process.execPath, args, division);
  const branch = `refresh-${Date.now()}`;
  git(division, 'switch', '-q', '-c', branch);
  node('src/cli.mjs', 'build');
  node('src/cli.mjs', 'check');
  const body = join(work, 'body.md');
  if (node('src/refresh-body.mjs', 'prepare', body) === 'none') {
    // A run that stopped after publishing resumes here.
    git(division, 'switch', '-q', 'main');
    return { number: '(already merged)', commit: git(division, 'rev-parse', 'HEAD') };
  }
  git(division, 'add', '--', 'dist');
  assert.deepEqual(git(division, 'status', '--porcelain').split('\n').filter((line) => line && !line.slice(3).startsWith('dist/')), [], 'only dist/ changed');
  git(division, 'commit', '-qm', title);
  git(division, 'push', '-q', 'origin', branch);
  const number = JSON.parse(gh('api', '-X', 'POST', `repos/${idOf('division')}/pulls`, '-f', `title=${title}`, '-f', `head=${branch}`, '-f', 'base=main', '-F', `body=@${body}`)).number;
  gh('pr', 'merge', String(number), '--repo', idOf('division'), '--merge', '--admin');
  git(division, 'switch', '-q', 'main');
  git(division, 'pull', '-q', '--ff-only');
  return { number, commit: git(division, 'rev-parse', 'HEAD') };
}
function authored(message) { git(division, 'add', '--', 'sources.json'); git(division, 'commit', '-qm', message); git(division, 'push', '-q', 'origin', 'HEAD:main'); }
function changeSource(name, message, edit) { const checkout = join(work, 'linked', name); edit(checkout); git(checkout, 'add', '-A'); git(checkout, 'commit', '-qm', message); git(checkout, 'push', '-q', 'origin', 'HEAD:main'); }

// The guide says to replace its source names with your own; this is that step.
const withOwnNames = (query) => query.replaceAll(/fixture%2F(ecommerce|warehouse|accounting)/g, (_, name) => encodeURIComponent(idOf(name)));

/** A fresh clone with git refused every transport afterwards, as a reader or a deployer has it. */
function readerClone(run) {
  const area = mkdtempSync(join(tmpdir(), 'source-graphs-reader-')), clone = join(area, 'division');
  try {
    gh('repo', 'clone', idOf('division'), clone, '--', '-q');
    symlinkSync(join(repoRoot, 'node_modules'), join(clone, 'node_modules'), 'dir');
    const commit = git(clone, 'rev-parse', 'HEAD');
    const offline = (script, ...args) => sh(process.execPath, [script, ...args], clone, { GIT_ALLOW_PROTOCOL: 'none' });
    const snapshot = () => {
      const output = join(area, `bundle-${Date.now()}`), id = offline('src/workspace/bundle-cli.mjs', '--catalog-commit', commit, '--registry-commit', commit, '--output', output);
      const manifest = json(join(output, 'manifests', `${id}.json`));
      return { manifest, projection: json(join(output, 'blobs', manifest.files.find((file) => file.role === 'projection').sha256)) };
    };
    return run({ clone, commit, offline, snapshot, answers: () => queriesIn(readFileSync(join(clone, 'docs/source-graphs.md'), 'utf8')).map((query) => ask(clone, withOwnNames(query))), catalog: json(join(clone, 'dist/catalog.json')) });
  } finally { rmSync(area, { recursive: true, force: true }); }
}
const statusOf = (catalog, name) => catalog.sources.find((source) => source.id === idOf(name));

async function run() {
  if (!opts['delete-warehouse']) throw new Error('run deletes the temporary Warehouse repository; pass --delete-warehouse to allow it');
  if (!existsSync(division)) throw new Error('run create first, with the same --work folder');
  console.log(`Machine: ${hostname()}\nRun by: ${opts.name}\nDivision: ${idOf('division')}\n`);
  const originals = new Map(NAMES.map((name) => [name, readOriginal(join(work, 'linked', name))]));

  const first = publish('chore: refresh division ontology catalog');
  pass('B1', `the graphs were collected from GitHub and published by pull request ${first.number}`);
  let answered;
  readerClone(({ clone, commit, offline, snapshot, answers, catalog }) => {
    const counts = NAMES.map((name) => { assert.equal(statusOf(catalog, name).commit, originals.get(name).commit); assert.deepEqual(statusOf(catalog, name).graph, { status: 'available', reason: null }); return checkNothingLost(clone, idOf(name), originals.get(name)); });
    const sum = (key) => counts.reduce((total, item) => total + item[key], 0);
    pass('B1 B2 B19 Q1', `${sum('statements')} statements and ${sum('citations')} cited texts equal the sources`);
    const kinds = new Set(ask(clone, 'SELECT DISTINCT ?g WHERE { GRAPH ?g { ?s ?p ?o } }').map((row) => row.g.split(':')[2]));
    assert.deepEqual([...kinds].sort(), ['cited', 'core', 'links', 'source', 'source-graph']);
    assert.deepEqual(catalog.links.map((link) => link.source).sort(), [idOf('ecommerce'), idOf('warehouse')]);
    pass('B4 B5', 'five kinds of named graph, and only the two reviewed links');
    answered = answers();
    checkOneSource(answered);
    checkAcrossSources(answered, originals);
    pass('B6 B7 B8 Q2', 'the six documented questions are answered from a fresh clone, with git refused the network');
    const { manifest } = snapshot();
    assert.ok(manifest.sources.length === 3 && manifest.sources.every((source) => source.graphStatus === 'available'));
    const output = join(tmpdir(), `source-graphs-c4-${Date.now()}`);
    try {
      offline('src/c4/cli.mjs', 'view', '--catalog-commit', commit, '--registry-commit', commit, '--output', output, '--level', 'context', '--focus', `${idOf('ecommerce')}=https://example.test/ecommerce/graph#system`);
      const view = json(join(output, 'view-context.json'));
      assert.ok(view.items.length > 1 && !view.gaps.some((gap) => gap.code === 'stale-binding'));
    } finally { rmSync(output, { recursive: true, force: true }); }
    pass('B11 B12', 'a snapshot and a C4 view build from the clone alone, with every binding intact');
  });
  const other = join(work, 'again');
  gh('repo', 'clone', idOf('division'), other, '--', '-q');
  symlinkSync(join(repoRoot, 'node_modules'), join(other, 'node_modules'), 'dir');
  sh(process.execPath, ['src/cli.mjs', 'check'], other);
  rmSync(other, { recursive: true });
  pass('B9', 'a second build from GitHub, in another clone, gives the same files');

  changeSource('accounting', 'Break the graph', (checkout) => writeFileSync(join(checkout, 'graph/broken.ttl'), 'not turtle\n'));
  changeSource('ecommerce', 'Mark the integration documents as unknown', (checkout) => writeFileSync(join(checkout, 'graph/coverage.ttl'), '@prefix kit: <https://ontology-kit.dev/schema#> .\n<https://example.test/ecommerce/graph#coverage-integrations> a kit:GraphCoverage ; kit:pathSelector "docs/integrations/**" ; kit:priority 9 ; kit:status kit:unknown ; kit:reason "Not reviewed yet" .\n'));
  const second = publish('chore: refresh division ontology catalog');
  readerClone(({ clone, snapshot, catalog }) => {
    assert.deepEqual([statusOf(catalog, 'accounting').graph.status, statusOf(catalog, 'accounting').commit], ['invalid', sh('git', ['rev-parse', 'HEAD'], join(work, 'linked/accounting'))]);
    assert.match(statusOf(catalog, 'accounting').graph.reason.detail, /graph\/broken\.ttl/);
    assert.equal(statusOf(catalog, 'warehouse').graph.status, 'available');
    const unknown = ask(clone, 'SELECT ?e ?text WHERE { GRAPH ?c { ?e <urn:division-ontology:term:coverageStatus> "unknown" ; <urn:division-ontology:term:citedText> ?text } }');
    assert.ok(unknown.length > 0);
    const { manifest, projection } = snapshot();
    assert.equal(manifest.sources.find((source) => source.id === idOf('accounting')).graphStatus, 'unavailable');
    assert.ok(projection.gaps.some((gap) => gap.code === 'evidence-uncovered' && gap.sourceId === idOf('ecommerce') && gap.reason.includes('docs/integrations/')));
    pass('B13 B18 B19', `a broken graph is shown as invalid with its file, and blocks nothing (pull request ${second.number})`);
    pass('B3 B14', `${unknown.length} citations are marked unknown and reported as gaps, and the snapshot still builds`);
  });
  changeSource('accounting', 'Mend the graph', (checkout) => rmSync(join(checkout, 'graph/broken.ttl')));
  changeSource('ecommerce', 'Mark them as covered again', (checkout) => rmSync(join(checkout, 'graph/coverage.ttl')));
  publish('chore: refresh division ontology catalog');
  readerClone(({ catalog, answers }) => { assert.equal(statusOf(catalog, 'accounting').graph.status, 'available'); const now = answers(); checkOneSource(now); checkAcrossSources(now, originals); });
  pass('B18', 'once mended, the graph comes back');

  const manifest = json(join(division, 'sources.json')), warehouse = statusOf(json(join(division, 'dist/catalog.json')), 'warehouse').commit;
  write(join(division, 'sources.json'), { ...manifest, retired: [idOf('warehouse')] });
  authored('Retire Warehouse');
  assert.ok(await deleteRepository('warehouse'), 'the temporary Warehouse repository was deleted');
  assert.throws(() => sh('git', ['ls-remote', `https://github.com/${idOf('warehouse')}.git`], work, { GIT_TERMINAL_PROMPT: '0' }));
  const last = publish('chore: refresh division ontology catalog');
  readerClone(({ clone, snapshot, answers, catalog }) => {
    assert.deepEqual([statusOf(catalog, 'warehouse').retired, statusOf(catalog, 'warehouse').commit, statusOf(catalog, 'warehouse').graph.status], [true, warehouse, 'available']);
    checkNothingLost(clone, idOf('warehouse'), originals.get('warehouse'));
    pass('B15', `Warehouse is retired and its repository deleted; everything it published is still there (pull request ${last.number})`);
    const now = answers();
    checkOneSource(now);
    checkAcrossSources(now, originals);
    const { manifest: published, projection } = snapshot();
    assert.ok(published.sources.every((source) => source.graphStatus === 'available'));
    assert.equal(projection.gaps.filter((gap) => gap.code === 'source-retired').length, 1);
    pass('B16', 'the six questions have the same answers, and a snapshot builds');
  });
  console.log(`\nPASS — ${step} deployed steps. The other three repositories are still there; run cleanup when you have finished with them.`);
}

async function cleanup() {
  if (!opts.yes) throw new Error('cleanup deletes the temporary repositories; pass --yes to allow it');
  for (const name of ['division', ...NAMES]) console.log(`${idOf(name)}: ${await deleteRepository(name) ? 'deleted' : 'already gone'}`);
}

try { await { create, run, cleanup }[mode](); } catch (error) {
  console.error(`\nFAIL${step ? ` after step ${step}` : ''} — ${error.message}\n${String(error.stderr ?? '').trim()}`.trim());
  process.exitCode = 1;
}
