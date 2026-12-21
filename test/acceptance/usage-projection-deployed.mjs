#!/usr/bin/env node
// Feature #441 acceptance in the deployed environment: the public division repository on GitHub.
//
//   read  Read-only. Reads dist/usage.json, dist/catalog.json, division.json, the documentation and the Pages
//         workflow at one commit through the GitHub contents API, checks them, finds the pull request that last
//         changed the projection and its merge-policy result, and re-runs the check from a clone at that commit.
//
// Usage:
//   node test/acceptance/usage-projection-deployed.mjs read [--repo owner/name] [--ref main] [--name "Your Name"]
//
// Every check runs to the end; the run prints a results table and exits nonzero if any check failed.
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, rmSync, symlinkSync } from 'node:fs';
import { hostname, tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { validateProjection } from '../../src/usage-format.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));

/**
 * Parses the command line.
 * @param {string[]} argv The arguments after the script name.
 * @returns {{mode: string, repo: string, ref: string, name: string}} The options.
 * @throws {Error} When the mode or a flag is unknown, or a flag has no value.
 */
function options(argv) {
  const [mode, ...rest] = argv;
  const values = { mode, repo: 'jamiemitchellconsultants/division-ontology', ref: 'main', name: process.env.USER ?? 'unknown' };
  for (let i = 0; i < rest.length; i += 2) {
    const [flag, value] = [rest[i], rest[i + 1]];
    if (!value) throw new Error(`missing value for ${flag}`);
    if (flag === '--repo') values.repo = value;
    else if (flag === '--ref') values.ref = value;
    else if (flag === '--name') values.name = value;
    else throw new Error(`unknown flag ${flag}`);
  }
  if (mode !== 'read') throw new Error('usage: usage-projection-deployed.mjs read [--repo owner/name] [--ref main] [--name "Your Name"]');
  return values;
}

/**
 * Runs gh as the signed-in user.
 * @param {string[]} args The gh arguments.
 * @returns {string} Its standard output.
 * @throws {Error} When gh fails, with its message.
 */
function gh(args) {
  const result = spawnSync('gh', args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  if (result.status !== 0) throw new Error(`gh ${args.slice(0, 3).join(' ')}: ${String(result.stderr).trim()}`);
  return result.stdout;
}
const api = (path) => JSON.parse(gh(['api', path]));
const rawAt = (repo, path, ref) => gh(['api', '-H', 'Accept: application/vnd.github.raw+json', `repos/${repo}/contents/${path}?ref=${ref}`]);
const sha256 = (text) => createHash('sha256').update(text).digest('hex');

async function main() {
  const opts = options(process.argv.slice(2));
  const commit = api(`repos/${opts.repo}/commits/${opts.ref}`).sha;
  console.log(`Machine: ${hostname()}\nRun by: ${opts.name}\nRepository: ${opts.repo} at ${opts.ref} = ${commit.slice(0, 7)}\n`);
  const at = (path) => rawAt(opts.repo, path, commit);
  const results = [];
  const check = async (id, title, fn) => {
    try { const note = await fn(); results.push([id, 'pass', title, note ?? '']); } catch (error) { results.push([id, 'FAIL', title, error.message]); }
  };
  const fail = (message) => { throw new Error(message); };

  let text = null;
  let projection = null;
  await check('R1', 'B1, B19: dist/usage.json is published and matches the version 1 format', () => {
    text = at('dist/usage.json');
    projection = JSON.parse(text);
    const problems = validateProjection(projection);
    if (problems.length) fail(problems.join('; '));
    return `${projection.sources.length} source(s)`;
  });
  await check('R2', 'B20: catalog.sha256 is the SHA-256 of dist/catalog.json at the same commit', () => {
    const actual = sha256(at('dist/catalog.json'));
    if (projection?.catalog.sha256 !== actual) fail(`${projection?.catalog.sha256} != ${actual}`);
  });
  await check('R3', 'B20: division.namespace is the namespace in division.json', () => {
    const namespace = JSON.parse(at('division.json')).namespace;
    if (projection?.division.namespace !== namespace) fail(`${projection?.division.namespace} != ${namespace}`);
  });
  await check('R4', 'B1, B5: every catalog source is listed once, with the catalog commit', () => {
    const catalog = JSON.parse(at('dist/catalog.json'));
    const expected = catalog.sources.map((s) => `${s.id}@${s.commit}`).sort();
    const actual = projection.sources.map((s) => `${s.id}@${s.commit}`).sort();
    if (JSON.stringify(expected) !== JSON.stringify(actual)) fail(`catalog ${expected.join(', ') || 'none'}; projection ${actual.join(', ') || 'none'}`);
  });
  await check('R5', 'B17, Q2: the bytes are the canonical serialisation, and a second read is identical', () => {
    if (text !== JSON.stringify(projection, null, 2) + '\n') fail('not canonical');
    if (sha256(at('dist/usage.json')) !== sha256(text)) fail('second read differs');
  });
  await check('R6', 'B19, Q6: the published format documentation has one valid example and no images', () => {
    const doc = at('docs/usage-projection.md');
    const examples = [...doc.matchAll(/^## Example$/gm)].length;
    if (examples !== 1) fail(`${examples} example sections`);
    const example = /## Example[\s\S]*?```json\n([\s\S]*?)```/.exec(doc)[1];
    const problems = validateProjection(JSON.parse(example));
    if (problems.length) fail(problems.join('; '));
    if (/!\[|<img|<svg|```mermaid/.test(doc)) fail('image or diagram found');
  });
  await check('R7', 'B24: the Pages workflow publishes only site/, and no workflow reads usage.json', () => {
    const pages = at('.github/workflows/pages.yml');
    const paths = [...pages.matchAll(/^\s+path: (.+)$/gm)].map((m) => m[1].trim());
    if (JSON.stringify(paths) !== '["site"]') fail(`Pages uploads ${paths.join(', ')}`);
    const workflows = api(`repos/${opts.repo}/contents/.github/workflows?ref=${commit}`).map((f) => f.path);
    const readers = workflows.filter((path) => /usage\.json/.test(at(path)));
    if (readers.length) fail(`read by ${readers.join(', ')}`);
  });
  await check('R8', 'B21: the projection reached main through a generated-only pull request that passed the merge policy', () => {
    const last = api(`repos/${opts.repo}/commits?path=dist/usage.json&sha=${commit}&per_page=1`)[0];
    if (!last) fail('no commit touches dist/usage.json');
    const pulls = api(`repos/${opts.repo}/commits/${last.sha}/pulls`);
    const pull = pulls.find((p) => p.merged_at);
    if (!pull) fail(`commit ${last.sha.slice(0, 7)} has no merged pull request`);
    const files = api(`repos/${opts.repo}/pulls/${pull.number}/files?per_page=100`).map((f) => f.filename);
    const authored = files.filter((path) => !path.startsWith('dist/'));
    if (authored.length) fail(`#${pull.number} also changes ${authored.join(', ')}`);
    const runs = api(`repos/${opts.repo}/commits/${pull.head.sha}/check-runs?check_name=merge-policy&per_page=100`).check_runs;
    if (!runs.some((run) => run.conclusion === 'success')) fail(`#${pull.number} has no successful merge-policy check`);
    return `#${pull.number}`;
  });
  await check('R9', 'B18, Q5: a fresh check from a clone at the commit finds every generated file current', () => {
    const dir = mkdtempSync(join(tmpdir(), 'usage-deployed-'));
    try {
      execFileSync('git', ['clone', '-q', `https://github.com/${opts.repo}.git`, dir], { stdio: 'pipe' });
      execFileSync('git', ['checkout', '-q', commit], { cwd: dir, stdio: 'pipe' });
      // The clone's own builder runs, so the check is the one at that commit; it borrows this checkout's installed packages.
      symlinkSync(join(repoRoot, 'node_modules'), join(dir, 'node_modules'), 'dir');
      const result = spawnSync(process.execPath, [join(dir, 'src/cli.mjs'), 'check'], { cwd: dir, encoding: 'utf8', env: { ...process.env, DIVISION_SOURCE_APP: 'disabled' } });
      if (result.status !== 0) fail((result.stdout + result.stderr).trim());
    } finally { rmSync(dir, { recursive: true, force: true }); }
  });

  const width = Math.max(...results.map((r) => r[2].length));
  for (const [id, state, title, note] of results) console.log(`${id.padEnd(3)} ${state.padEnd(4)} ${title.padEnd(width)}  ${note}`);
  const failed = results.filter((r) => r[1] !== 'pass').length;
  console.log(failed ? `\nFAIL — ${failed} of ${results.length} deployed checks (read)` : `\nPASS — ${results.length} deployed checks (read)`);
  process.exitCode = failed ? 1 : 0;
}

main().catch((error) => { console.error(error.message); process.exitCode = 2; });
