#!/usr/bin/env node
// Feature #478 acceptance in a deployed division: its repository on GitHub.
//
//   read  Read-only. Clones the division, and nothing else, then works from that clone alone: loads the published files into
//         a SPARQL engine, compares every collected graph's status and commit with the catalog, builds a workspace snapshot,
//         and checks how the published files reached the branch.
//
// Usage:
//   node test/acceptance/source-graphs-deployed.mjs read [--repo owner/name] [--ref main] [--name "Your Name"] [--no-apps]
//
// --no-apps: the division has no GitHub Apps, so its merge policy cannot read private sources and D6 is not checked.
// Every check runs to the end. It prints a results table and exits nonzero if any check failed.
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, symlinkSync } from 'node:fs';
import { hostname, tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import oxigraph from 'oxigraph';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));
const TERM = 'urn:division-ontology:term:';

function options([mode, ...rest]) {
  const values = { repo: 'jamiemitchellconsultants/division-ontology', ref: 'main', name: process.env.USER ?? 'unknown' };
  if (rest.includes('--no-apps')) { values.noApps = true; rest.splice(rest.indexOf('--no-apps'), 1); }
  for (let i = 0; i < rest.length; i += 2) {
    const name = { '--repo': 'repo', '--ref': 'ref', '--name': 'name' }[rest[i]];
    if (!name || !rest[i + 1]) throw new Error(`unknown or incomplete flag ${rest[i]}`);
    values[name] = rest[i + 1];
  }
  if (mode !== 'read') throw new Error('usage: source-graphs-deployed.mjs read [--repo owner/name] [--ref main] [--name "Your Name"] [--no-apps]');
  return values;
}
const api = (path) => JSON.parse(execFileSync('gh', ['api', path], { encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'] }));
const fail = (message) => { throw new Error(message); };

const opts = options(process.argv.slice(2));
const area = mkdtempSync(join(tmpdir(), 'source-graphs-deployed-')), clone = join(area, 'division');
const results = [];
async function check(id, title, run) {
  try { results.push([id, 'pass', title, (await run()) ?? '']); } catch (error) { results.push([id, 'FAIL', title, error.message.trim().split('\n').slice(0, 3).join(' ')]); }
}
try {
  execFileSync('gh', ['repo', 'clone', opts.repo, clone, '--', '-q'], { stdio: 'pipe' });
  const git = (...args) => execFileSync('git', args, { cwd: clone, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
  git('checkout', '-q', opts.ref);
  const commit = git('rev-parse', 'HEAD');
  console.log(`Machine: ${hostname()}\nRun by: ${opts.name}\nRepository: ${opts.repo} at ${opts.ref} = ${commit.slice(0, 7)}\n`);
  // From here the clone's own commands run, with git refused every transport, so nothing can reach a source.
  symlinkSync(join(repoRoot, 'node_modules'), join(clone, 'node_modules'), 'dir');
  const run = (script, ...args) => spawnSync(process.execPath, [script, ...args], { cwd: clone, encoding: 'utf8', maxBuffer: 1 << 28, env: { ...process.env, GIT_ALLOW_PROTOCOL: 'none' } });
  const catalog = JSON.parse(readFileSync(join(clone, 'dist/catalog.json'), 'utf8'));
  const store = new oxigraph.Store();
  const ask = (query) => store.query(query).map((row) => Object.fromEntries([...row].map(([name, term]) => [name, term.value])));

  await check('D1', 'B6, B8: a standard SPARQL engine loads both published files, and the six documented queries run', () => {
    for (const name of ['combined.nq', 'graphs.nq']) store.load(readFileSync(join(clone, 'dist', name), 'utf8'), { format: 'application/n-quads' });
    const queries = [...readFileSync(join(clone, 'docs/source-graphs.md'), 'utf8').matchAll(/```sparql\n([\s\S]*?)```/g)];
    if (queries.length !== 6) fail(`${queries.length} queries`);
    for (const [, query] of queries) store.query(query);
    return `${store.size} statements`;
  });
  await check('D2', 'B1, B4, B19: every source has a graph status, and exactly the available ones have a graph, at the catalog commit', () => {
    const graphs = new Set(ask('SELECT DISTINCT ?g WHERE { GRAPH ?g { ?s ?p ?o } }').map((row) => row.g).filter((name) => name.startsWith('urn:division-ontology:source-graph:')));
    const readable = readFileSync(join(clone, 'dist/catalog.md'), 'utf8');
    for (const { id, commit: at, graph } of catalog.sources) {
      if (!graph || (graph.status === 'available') !== (graph.reason === null)) fail(`${id}: ${JSON.stringify(graph)}`);
      if (graphs.delete(`urn:division-ontology:source-graph:${encodeURIComponent(id)}:${at}`) !== (graph.status === 'available')) fail(`${id}: ${graph.status}, but its graph is ${graph.status === 'available' ? 'missing' : 'present'}`);
      if (!readable.split('\n').some((line) => line.startsWith(`| ${id} |`) && line.includes(`| ${graph.status}`))) fail(`${id}: status is not in catalog.md`);
    }
    if (graphs.size) fail(`graphs with no source: ${[...graphs].join(', ')}`);
    return `${catalog.sources.length} source(s), ${catalog.sources.filter((source) => source.graph.status === 'available').length} with a graph`;
  });
  await check('D3', 'B2, B3: every evidence record has its cited text and coverage status', () => {
    const [{ missing }] = ask(`SELECT (COUNT(?e) AS ?missing) WHERE { GRAPH ?g { ?e a <https://ontology-kit.dev/schema#GraphEvidence> } BIND(IRI(REPLACE(STR(?g), ":source-graph:", ":cited:")) AS ?c)
      FILTER NOT EXISTS { GRAPH ?c { ?e <${TERM}citedText> ?text ; <${TERM}coverageStatus> ?status } } }`);
    if (missing !== '0') fail(`${missing} without`);
    return `${ask(`SELECT ?e WHERE { GRAPH ?g { ?e <${TERM}citedText> ?t . ?e <${TERM}coverageStatus> ?s } }`).length} citation(s)`;
  });
  await check('D4', 'B11, B13: a workspace snapshot builds from the clone alone, with every source in it', () => {
    const output = join(area, 'bundle'), built = run('src/workspace/bundle-cli.mjs', '--catalog-commit', commit, '--registry-commit', commit, '--output', output);
    if (built.status !== 0) fail(built.stderr);
    const manifest = JSON.parse(readFileSync(join(output, 'manifests', readdirSync(join(output, 'manifests'))[0]), 'utf8'));
    for (const source of catalog.sources) if (manifest.sources.find((item) => item.id === source.id)?.graphStatus !== (source.graph.status === 'available' ? 'available' : 'unavailable')) fail(`${source.id} differs in the snapshot`);
    return built.stdout.trim().slice(0, 12);
  });
  await check('D5', 'B15: every retired source is still published at a commit', () => {
    const { retired = [] } = JSON.parse(readFileSync(join(clone, 'sources.json'), 'utf8'));
    for (const id of retired) if (!catalog.sources.some((source) => source.id === id && source.retired && source.commit)) fail(`${id} is not in the catalog as retired`);
    for (const source of catalog.sources) if (source.retired && !retired.includes(source.id)) fail(`${source.id} is shown as retired but is not listed`);
    return `${retired.length} retired`;
  });
  if (opts.noApps) results.push(['D6', 'skip', 'B9, B10: not checked, because this division has no GitHub Apps', '']);
  else await check('D6', 'B9, B10: dist/graphs.nq came from a merged, generated-only pull request that passed the merge policy', () => {
    if (!existsSync(join(clone, 'dist/graphs.nq'))) fail('dist/graphs.nq is not published');
    const last = git('log', '-1', '--no-merges', '--format=%H', '--', 'dist/graphs.nq');
    const pull = api(`repos/${opts.repo}/commits/${last}/pulls`).find((item) => item.merged_at) ?? fail(`commit ${last.slice(0, 7)} has no merged pull request`);
    const authored = api(`repos/${opts.repo}/pulls/${pull.number}/files?per_page=100`).map((file) => file.filename).filter((path) => !path.startsWith('dist/'));
    if (authored.length) fail(`pull request ${pull.number} also changes ${authored.join(', ')}`);
    if (!api(`repos/${opts.repo}/commits/${pull.head.sha}/check-runs?check_name=merge-policy&per_page=100`).check_runs.some((item) => item.conclusion === 'success')) fail(`pull request ${pull.number} did not pass merge-policy`);
    return `pull request ${pull.number}`;
  });
  if (!catalog.sources.some((source) => !source.retired)) await check('D7', 'B9: the clone passes its own check', () => { const result = run('src/cli.mjs', 'check'); if (result.status !== 0) fail(result.stderr); });
} finally { rmSync(area, { recursive: true, force: true }); }

const width = Math.max(...results.map((row) => row[2].length));
for (const [id, state, title, note] of results) console.log(`${id}  ${state}  ${title.padEnd(width)}  ${note}`);
const failed = results.filter((row) => row[1] === 'FAIL').length;
console.log(failed ? `\nFAIL — ${failed} of ${results.length} deployed checks` : `\nPASS — ${results.filter((row) => row[1] === 'pass').length} deployed checks (read)`);
process.exitCode = failed ? 1 : 0;
