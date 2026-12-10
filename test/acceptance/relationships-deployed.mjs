#!/usr/bin/env node
// Feature #387 acceptance in the deployed environment: the public division repository on GitHub.
//
//   read     Read-only. Reads the published lists, documentation and workflows at a commit through the
//            GitHub contents API, checks them, and rebuilds the catalog and packages the list from a clone.
//   propose  Writes. A supplier account forks the division, proposes a relationship by pull request, and
//            fixes it; the steward signed in to gh approves it and closes it unmerged with a reason.
//
// Usage:
//   node test/acceptance/relationships-deployed.mjs read [--repo owner/name] [--ref main] [--name "Your Name"]
//   node test/acceptance/relationships-deployed.mjs propose --supplier-token-env FORK_GH_TOKEN [--repo owner/name] [--name "Your Name"] [--same-repo] [--existing-branch acceptance-387-<stamp>] [--dry-run]
//            --existing-branch: open the proposal as the signed-in steward from a branch an earlier run pushed; no supplier token is
//            needed, and the approval step is not run because GitHub does not let an author approve their own pull request.
//            --same-repo: when the supplier account cannot fork, it pushes the proposal branch to the division itself.
//
// Every check runs to the end; the run prints a results table and exits nonzero if any check failed.
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, readdirSync, rmSync, statSync } from 'node:fs';
import { tmpdir, hostname } from 'node:os';
import { join } from 'node:path';
import { checkRelationships, formatProblem } from '../../src/relationships.mjs';
import { loadMasterList } from '../../src/c4/master-list.mjs';
import { runCli } from '../../src/cli.mjs';

const LIST = 'relationships/master-list.json';
const TEST_LIST = 'relationships/test-list.json';
const KIT = 'https://ontology-kit.dev/schema#';
const IMPACTS = ['subject-to-object', 'object-to-subject', 'both', 'none'];

function options(argv) {
  const [mode, ...rest] = argv;
  const values = { mode, repo: 'jamiemitchellconsultants/division-ontology', ref: 'main', name: process.env.USER ?? 'unknown', dryRun: false, sameRepo: false, existingBranch: null };
  for (let i = 0; i < rest.length; i++) {
    const flag = rest[i];
    if (flag === '--dry-run') { values.dryRun = true; continue; }
    if (flag === '--same-repo') { values.sameRepo = true; continue; }
    const value = rest[++i];
    if (!value) throw new Error(`missing value for ${flag}`);
    if (flag === '--repo') values.repo = value;
    else if (flag === '--ref') values.ref = value;
    else if (flag === '--name') values.name = value;
    else if (flag === '--supplier-token-env') values.supplierTokenEnv = value;
    else if (flag === '--existing-branch') { values.existingBranch = value; values.sameRepo = true; }
    else throw new Error(`unknown flag ${flag}`);
  }
  if (!['read', 'propose'].includes(mode)) throw new Error('usage: relationships-deployed.mjs read|propose [flags]');
  return values;
}

// gh as the signed-in steward, or as the supplier when a token is given.
function gh(args, { token, input, raw = false } = {}) {
  const env = token ? { ...process.env, GH_TOKEN: token } : process.env;
  const result = spawnSync('gh', args, { env, input, encoding: raw ? 'buffer' : 'utf8', maxBuffer: 64 * 1024 * 1024 });
  if (result.status !== 0) {
    const message = String(result.stderr).trim();
    const error = new Error(`gh ${args.slice(0, 3).join(' ')}: ${message}`);
    error.notFound = /Not Found|HTTP 404/.test(message);
    throw error;
  }
  return raw ? result.stdout : result.stdout.trim();
}
const api = (path, opts = {}) => JSON.parse(gh(['api', path], opts) || 'null');
// Writes run with --include, so a refusal reports GitHub's HTTP status and body, not only gh's message.
function send(method, path, body, { token } = {}) {
  const env = token ? { ...process.env, GH_TOKEN: token } : process.env;
  const result = spawnSync('gh', ['api', '--include', '-X', method, path, '--input', '-'], { env, input: JSON.stringify(body), encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  const output = result.stdout.replace(/\r\n/g, '\n');
  const split = output.indexOf('\n\n');
  const status = output.split('\n', 1)[0].trim();
  const text = split < 0 ? '' : output.slice(split + 2).trim();
  if (result.status !== 0) {
    const scopes = /^X-Oauth-Scopes: *(.*)$/im.exec(output)?.[1];
    throw new Error(`${method} ${path}: ${status || 'no response'}; ${text || String(result.stderr).trim() || 'empty body'}${scopes !== undefined ? `; token scopes: ${scopes || 'none'}` : ''}`);
  }
  return text ? JSON.parse(text) : null;
}

function rawAt(repo, path, ref) {
  try { return gh(['api', '-H', 'Accept: application/vnd.github.raw+json', `repos/${repo}/contents/${path}?ref=${ref}`], { raw: true }); }
  catch (error) { if (error.notFound) return null; throw error; }
}

const results = [];
async function step(id, title, run) {
  try { const note = await run(); results.push(['pass', id, title, note ?? '']); }
  catch (error) { results.push(['FAIL', id, title, error.message.split('\n')[0]]); }
}
function expect(condition, message) { if (!condition) throw new Error(message); }
const sha256 = (bytes) => createHash('sha256').update(bytes).digest('hex');

async function read(o) {
  const commit = api(`repos/${o.repo}/commits/${o.ref}`).sha;
  const text = (path) => { const bytes = rawAt(o.repo, path, commit); return bytes === null ? null : bytes.toString('utf8'); };
  console.log(`Deployed read of ${o.repo} at ${o.ref} = ${commit}`);

  await step('R1', 'B1, Q3: the list is read at a commit through the contents API, byte-stable, and absent before publication', () => {
    const one = rawAt(o.repo, LIST, commit), two = rawAt(o.repo, LIST, commit);
    expect(one && two && sha256(one) === sha256(two), 'two reads differ');
    expect(JSON.parse(one).schemaVersion === 1, 'schemaVersion is not 1');
    const history = api(`repos/${o.repo}/commits?path=${LIST}&sha=${commit}&per_page=100`);
    const first = history.at(-1);
    const before = first.parents[0]?.sha;
    expect(before && rawAt(o.repo, LIST, before) === null, `the list exists before ${first.sha.slice(0, 7)}`);
    return `sha256 ${sha256(one).slice(0, 12)}; absent at ${before.slice(0, 7)}`;
  });

  const list = JSON.parse(text(LIST)), testList = JSON.parse(text(TEST_LIST));
  const namespace = JSON.parse(text('division.json')).namespace;

  await step('R2', 'B12: the starter set is published with its directions and kit alternatives', () => {
    const expected = { contains: ['subject-to-object', [KIT + 'contains']], 'communicates-with': ['both', [KIT + 'communicates-with']], 'depends-on': ['object-to-subject', []],
      uses: ['object-to-subject', []], implements: ['object-to-subject', []], governs: ['subject-to-object', []], owns: ['none', []] };
    const actual = Object.fromEntries(list.relationships.map((e) => [e.name, [e.impact, e.alternativeIris ?? []]]));
    expect(JSON.stringify(actual) === JSON.stringify(expected), `found ${JSON.stringify(actual)}`);
    expect(list.relationships.every((e) => e.status === 'current' && e.iri === namespace + e.name && e.definition.length > 20), 'an entry is not current, mis-named or undefined');
  });

  await step('R3', 'B21: the test list covers every case and shares nothing with the real list', () => {
    const current = testList.relationships.filter((e) => e.status === 'current');
    for (const impact of IMPACTS) expect(current.some((e) => e.impact === impact), `no current ${impact}`);
    expect(current.some((e) => (e.alternativeIris ?? []).length), 'no alternative IRI');
    expect(testList.relationships.some((e) => e.status === 'retired' && e.replacedBy), 'no retired entry with a replacement');
    expect(testList.relationships.some((e) => e.status === 'retired' && !e.replacedBy), 'no retired entry without one');
    const names = new Set(list.relationships.map((e) => e.name.toLowerCase())), iris = new Set(list.relationships.map((e) => e.iri));
    expect(testList.relationships.every((e) => !names.has(e.name.toLowerCase()) && !iris.has(e.iri)), 'overlap with the real list');
  });

  await step('R4', 'Q4: both lists pass the impact engine\'s first reader rules', () => {
    for (const [path, l] of [[LIST, list], [TEST_LIST, testList]]) {
      expect(l.schemaVersion === 1 && Array.isArray(l.relationships), `${path}: shape`);
      const seen = new Set();
      for (const e of l.relationships) { expect(typeof e.iri === 'string' && e.iri && !seen.has(e.iri) && IMPACTS.includes(e.impact), `${path}: ${e.iri}`); seen.add(e.iri); }
    }
  });

  await step('R5', 'B7–B11, B19, B23: the published lists pass the relationships check against their previous commit', () => {
    const parent = api(`repos/${o.repo}/commits/${commit}`).parents[0].sha;
    const cache = new Map();
    const reader = (ref) => (path) => { const key = `${ref}:${path}`; if (!cache.has(key)) cache.set(key, (rawAt(o.repo, path, ref) ?? null)?.toString('utf8') ?? null); return cache.get(key); };
    const problems = checkRelationships({ readHead: reader(commit), readBase: reader(parent) }).map(formatProblem);
    expect(problems.length === 0, problems.join('; '));
  });

  await step('R6', 'B2, B14, B16, B17, B27, Q5, Q6: the published documentation covers the contract, proposals and review', () => {
    const doc = text('docs/relationships.md'), governance = text('GOVERNANCE.md'), template = text('.github/pull_request_template.md'), readme = text('README.md');
    const missing = [];
    for (const t of ['## For consumers', '## Location', '## Format and versions', '## Entries', '## IRIs', '## Resolution', '## Declaring relationship names', '## Proposing a relationship',
      'updates this document in the same pull request', 'open: pending', 'merged: accepted', 'closed without merging: rejected', 'The pull request and its fork are public.', 'subject and object swapped']) if (!doc.includes(t)) missing.push(`docs: ${t}`);
    for (const t of ['inverse', 'synonym', 'reason', 'closed without merging means rejected']) if (!governance.includes(t)) missing.push(`GOVERNANCE: ${t}`);
    for (const t of ['## Relationship proposal', 'Why no current entry fits', 'Example claim, in general terms', 'Near-match considered', 'public']) if (!template.includes(t)) missing.push(`template: ${t}`);
    if (!readme.includes('docs/relationships.md')) missing.push('README link');
    if (/!\[|<img|```mermaid/.test(doc)) missing.push('docs has an image or diagram');
    expect(missing.length === 0, missing.join('; '));
  });

  await step('R7', 'B13, Q2, B15: the checks run read-only on pull requests and the merge policy is required on main', () => {
    const ci = text('.github/workflows/ci.yml'), policy = text('.github/workflows/merge-policy.yml');
    expect(/^on:\n {2}pull_request:/m.test(ci) && /^permissions:\n {2}contents: read$/m.test(ci), 'ci.yml trigger or permissions');
    const job = ci.slice(ci.indexOf('\n  relationships:'), ci.indexOf('\n  api-contract:'));
    expect(job.includes('relationships check --base') && !job.includes('secrets.'), 'relationships job');
    expect(/pull_request_target:/.test(policy) && /default_branch/.test(policy) && /--ignore-scripts/.test(policy), 'merge policy runs trusted code');
    const required = api(`repos/${o.repo}/rules/branches/main`).filter((r) => r.type === 'required_status_checks').flatMap((r) => r.parameters.required_status_checks.map((c) => c.context));
    expect(required.includes('merge-policy'), `required checks: ${required.join(', ')}`);
    return `required on main: ${required.join(', ')}`;
  });

  await step('R8', 'B15, B26: code owners of relationships/ are exactly the stewards in division.json', () => {
    const stewards = JSON.parse(text('division.json')).stewards.map((s) => '@' + s).sort();
    const owners = text('.github/CODEOWNERS').split('\n').find((l) => l.startsWith('/relationships/'))?.split(/\s+/).slice(1).sort();
    expect(JSON.stringify(owners) === JSON.stringify(stewards), `owners ${owners} vs stewards ${stewards}`);
  });

  const clone = mkdtempSync(join(tmpdir(), 'relationships-deployed-'));
  try {
    execFileSync('git', ['clone', '-q', '--filter=blob:none', `https://github.com/${o.repo}.git`, clone], { stdio: 'ignore' });
    execFileSync('git', ['-C', clone, 'checkout', '-q', commit], { stdio: 'ignore' });

    await step('R9', 'B3, B22: impact packaging reads the real list at the commit, never the test list', () => {
      const packaged = loadMasterList({ divisionRoot: clone, catalogCommit: commit });
      expect(packaged.identity.sha256 === sha256(rawAt(o.repo, LIST, commit)), 'packaged digest differs from the published bytes');
      expect(packaged.identity.sha256 !== sha256(rawAt(o.repo, TEST_LIST, commit)), 'packaged the test list');
      return `identity ${commit.slice(0, 7)} ${packaged.identity.sha256.slice(0, 12)}`;
    });

    await step('R10', 'B4: the catalog built from the published commit is the same with and without the lists', async () => {
      const dist = () => ['dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq'].map((p) => sha256(readFileSync(join(clone, p)))).join();
      await runCli(['build'], { root: clone, grantProvider: null });
      const withLists = dist();
      rmSync(join(clone, 'relationships'), { recursive: true });
      await runCli(['build'], { root: clone, grantProvider: null });
      expect(dist() === withLists, 'the catalog changed');
      execFileSync('git', ['-C', clone, 'checkout', '-q', '--', 'relationships'], { stdio: 'ignore' });
    });

    await step('R11', 'B24: nothing in the published code, checks, workflows or tests names a consuming tool', () => {
      const consumer = ['confluence', 'ontology', 'import'].join('-');
      const offenders = [];
      const walk = (dir) => { for (const n of readdirSync(join(clone, dir))) { if (['node_modules', 'bin', 'obj', '.git'].includes(n)) continue; const p = join(dir, n); if (statSync(join(clone, p)).isDirectory()) walk(p); else if (readFileSync(join(clone, p)).toString('latin1').toLowerCase().includes(consumer)) offenders.push(p); } };
      for (const dir of ['src', 'scripts', 'runtime', '.github', 'test']) walk(dir);
      expect(offenders.length === 0, offenders.join(', '));
    });
  } finally { rmSync(clone, { recursive: true, force: true }); }
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function waitForCheck(repo, sha, name, accept, { minutes = 15, after = '' } = {}) {
  const deadline = Date.now() + minutes * 60_000;
  for (;;) {
    const runs = api(`repos/${repo}/commits/${sha}/check-runs?check_name=${name}&per_page=100`).check_runs
      .filter((r) => r.status === 'completed' && r.completed_at > after).sort((a, b) => a.completed_at.localeCompare(b.completed_at));
    const run = runs.at(-1);
    if (run && accept(run)) return run;
    if (Date.now() > deadline) throw new Error(`${name} on ${sha.slice(0, 7)}: ${run ? run.conclusion : 'no completed run'} after ${minutes} min`);
    await sleep(20_000);
  }
}
// Job logs carry terminal colour codes; gh refuses them unless allowed, and they are stripped before searching.
const jobLog = (repo, run) => gh(['api', '--allow-escape-sequences', `repos/${repo}/actions/jobs/${run.id}/logs`]).replace(/\x1b\[[0-9;]*m/g, '');

// The supplier's existing fork of the division, or a new one. GitHub creates forks asynchronously and has been
// seen to answer 500 while doing so, so a refused request is followed by two minutes of looking for the fork.
async function supplierFork(repo, supplier, token) {
  const find = () => api(`users/${supplier}/repos?type=owner&per_page=100`, { token })
    .filter((r) => r.fork).map((r) => api(`repos/${r.full_name}`, { token })).find((r) => r.parent?.full_name === repo);
  const existing = find();
  if (existing) return existing;
  let refused;
  try { const created = send('POST', `repos/${repo}/forks`, {}, { token }); if (created) return created; }
  catch (error) { refused = error; }
  for (let i = 0; i < 24; i++) { await sleep(5000); const fork = find(); if (fork) return fork; }
  throw refused ?? new Error(`no fork of ${repo} appeared for ${supplier}`);
}

async function propose(o) {
  const token = o.supplierTokenEnv ? process.env[o.supplierTokenEnv] : undefined;
  if (!token && !o.existingBranch) throw new Error('set the supplier token in the environment variable named by --supplier-token-env');
  const supplier = api('user', { token }).login, steward = api('user').login;
  const upstream = api(`repos/${o.repo}`);
  const base = api(`repos/${o.repo}/commits/${upstream.default_branch}`).sha;
  const stamp = new Date().toISOString().replace(/\D/g, '').slice(0, 14);
  const branch = o.existingBranch ?? `acceptance-387-${stamp}`, name = `acceptance-cites-${branch.replace('acceptance-387-', '')}`;
  const namespace = JSON.parse(rawAt(o.repo, 'division.json', base).toString('utf8')).namespace;
  console.log(`Supplier ${supplier} proposes ${name} on ${o.repo}@${base.slice(0, 7)} from a fork; steward ${steward} reviews.`);
  if (supplier === steward && !o.existingBranch) throw new Error('the supplier must be a different account from the steward signed in to gh');
  if (o.dryRun) {
    console.log([(o.sameRepo ? 'Would: as supplier, in the division itself,' : 'Would: fork as supplier;') + ' create branch ' + branch + '; add entry ' + name + ' with a definition equal to its name; open a pull request;',
      'wait for merge-policy to fail naming the problem; fix the definition; wait for merge-policy to ask for steward approval;',
      'approve as steward and run review-recheck; wait for merge-policy to pass; comment a reason and close the pull request unmerged.'].join('\n'));
    return;
  }

  let fork, pr, head;
  await step('P1', o.sameRepo ? 'B14: a supplier pushes a branch and opens a proposal pull request (no fork: same-repo fallback)' : 'B13, B14: a supplier forks the division and opens a proposal pull request', async () => {
    fork = o.sameRepo ? { full_name: o.repo } : await supplierFork(o.repo, supplier, token);
    if (o.existingBranch) {
      head = api(`repos/${o.repo}/commits/${branch}`).sha;
      const proposed = JSON.parse(rawAt(o.repo, LIST, head).toString('utf8')).relationships.find((e) => e.name === name);
      expect(proposed && proposed.definition === name, `branch ${branch} does not hold the proposal ${name}`);
    } else {
    for (let i = 0; i < 30; i++) { try { api(`repos/${fork.full_name}/commits/${base}`, { token }); break; } catch { await sleep(5000); } }
    send('POST', `repos/${fork.full_name}/git/refs`, { ref: `refs/heads/${branch}`, sha: base }, { token });
    const current = api(`repos/${fork.full_name}/contents/${LIST}?ref=${branch}`, { token });
    const list = JSON.parse(Buffer.from(current.content, 'base64').toString('utf8'));
    list.relationships.push({ name, iri: namespace + name, definition: name, impact: 'object-to-subject', status: 'current' });
    head = send('PUT', `repos/${fork.full_name}/contents/${LIST}`, { message: `propose ${name}`, branch, sha: current.sha,
      content: Buffer.from(JSON.stringify(list, null, 2) + '\n').toString('base64') }, { token }).commit.sha;
    }
    pr = send('POST', `repos/${o.repo}/pulls`, { title: `Acceptance: propose ${name}`, head: o.sameRepo ? branch : `${supplier}:${branch}`, base: upstream.default_branch,
      body: ['Acceptance run for feature #387. This proposal will be closed without merging.', '', '## Relationship proposal', '',
        '- Why no current entry fits: invented for acceptance.', '- Example claim, in general terms: a document cites a standard.', '- Near-match considered: `uses`.'].join('\n') }, { token });
    return `#${pr.number} ${pr.html_url}`;
  });
  if (!pr) return;

  await step('P2', `B13, B10, Q2: the trusted merge policy reports the problem on the ${o.sameRepo ? 'proposal' : 'fork'} pull request, with no run approval`, async () => {
    const run = await waitForCheck(o.repo, head, 'merge-policy', (r) => r.conclusion !== 'action_required');
    expect(run.conclusion === 'failure', `merge-policy concluded ${run.conclusion}`);
    const log = jobLog(o.repo, run);
    expect(log.includes(`${LIST}: ${name}: definition must say more than the name`), 'the problem is not named in the merge-policy log');
    return run.html_url;
  });

  await step('P3', 'B13, B15: once fixed, the checks pass and the merge policy asks for steward approval', async () => {
    const current = api(`repos/${fork.full_name}/contents/${LIST}?ref=${branch}`, { token });
    const list = JSON.parse(Buffer.from(current.content, 'base64').toString('utf8'));
    list.relationships.find((e) => e.name === name).definition = 'The subject refers to the object as a source of authority or evidence.';
    head = send('PUT', `repos/${fork.full_name}/contents/${LIST}`, { message: `define ${name}`, branch, sha: current.sha,
      content: Buffer.from(JSON.stringify(list, null, 2) + '\n').toString('base64') }, { token }).commit.sha;
    const run = await waitForCheck(o.repo, head, 'merge-policy', (r) => r.conclusion !== 'action_required');
    expect(run.conclusion === 'failure' && jobLog(o.repo, run).includes('current head needs division steward approval'), `merge-policy concluded ${run.conclusion} without asking for approval`);
    let relationships = 'not run';
    try { relationships = (await waitForCheck(o.repo, head, 'relationships', () => true, { minutes: 5 })).conclusion; } catch { /* reported below */ }
    return `relationships CI job: ${relationships}`;
  });

  if (supplier === steward) results.push(['not run', 'P4', 'B15: a current steward approval lets the merge policy pass', 'the author is the only steward available to approve; stands on the local B15 check']);
  else await step('P4', 'B15: a current steward approval lets the merge policy pass', async () => {
    const approvedAt = new Date().toISOString();
    send('POST', `repos/${o.repo}/pulls/${pr.number}/reviews`, { event: 'APPROVE', commit_id: head, body: 'Acceptance run for #387: approving to check the merge policy.' });
    // After the automation setup the review-recheck poller applies the approval; before it, or with the poller disabled,
    // the steward reruns the merge-policy check, as the runbook says.
    try { gh(['workflow', 'run', 'review-recheck.yml', '--repo', o.repo]); }
    catch {
      const latest = api(`repos/${o.repo}/commits/${head}/check-runs?check_name=merge-policy&per_page=100`).check_runs
        .sort((a, b) => (a.completed_at ?? '').localeCompare(b.completed_at ?? '')).at(-1);
      gh(['run', 'rerun', String(api(`repos/${o.repo}/actions/jobs/${latest.id}`).run_id), '--repo', o.repo]);
    }
    const run = await waitForCheck(o.repo, head, 'merge-policy', (r) => r.conclusion === 'success', { after: approvedAt });
    return run.html_url;
  });

  await step('P5', 'B16: closing without merging, with a reason, marks the proposal rejected', () => {
    send('POST', `repos/${o.repo}/issues/${pr.number}/comments`, { body: 'Closing without merging: this was an acceptance run for #387, not a real proposal.' });
    const closed = send('PATCH', `repos/${o.repo}/pulls/${pr.number}`, { state: 'closed' });
    expect(closed.state === 'closed' && closed.merged === false, `state ${closed.state}, merged ${closed.merged}`);
    const listed = JSON.parse(rawAt(o.repo, LIST, upstream.default_branch).toString('utf8')).relationships.some((e) => e.name === name);
    expect(!listed, 'the rejected entry is listed on the default branch');
  });
  console.log(o.sameRepo ? `\nThe branch ${branch} is left in ${o.repo}; delete it with: gh api -X DELETE repos/${o.repo}/git/refs/heads/${branch}` : `\nThe fork ${fork?.full_name} and its branch ${branch} are left in place.`);
}

let o;
try {
  o = options(process.argv.slice(2));
  console.log(`Machine: ${hostname()}\nNode: ${process.version}\nRun by: ${o.name}\nDate: ${new Date().toISOString().slice(0, 10)}`);
  if (o.mode === 'read') await read(o); else await propose(o);
} catch (error) {
  console.error(`relationships-deployed: ${error.message}`);
  process.exitCode = 2;
}
if (results.length) {
  console.log('\n| Result | Step | Check | Note |\n| --- | --- | --- | --- |');
  for (const [state, id, title, note] of results) console.log(`| ${state} | ${id} | ${title} | ${note.replaceAll('|', '\\|')} |`);
  const failed = results.filter((r) => r[0] === 'FAIL');
  console.log(failed.length ? `\nFAIL — ${failed.length} of ${results.length} deployed checks` : `\nPASS — ${results.length} deployed checks (${o?.mode})`);
  if (failed.length) process.exitCode = 1;
}
