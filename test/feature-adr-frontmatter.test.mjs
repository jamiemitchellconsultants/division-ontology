import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { checkAdrChange } from '../scripts/feature-lib.mjs';
import { main, prFrontmatterReasons } from '../scripts/feature.mjs';

const adr = ({ status = 'accepted', date = '2026-11-21', feature = 145, supersedes, by, body = '# 0022 — Keep view state in the browser\n\nBody.\n' } = {}) =>
  ['---', `status: ${status}`, `date: ${date}`, `feature: ${feature}`,
    ...(supersedes ? [`supersedes: [${supersedes.join(', ')}]`] : []),
    ...(by ? [`superseded-by: ${by}`] : []), '---', '', body].join('\n');

const P22 = 'docs/adr/0022-keep-view-state.md';
const P46 = 'docs/adr/0046-hold-one-graph.md';
const finder = (texts) => (id) => texts[id] ?? null;
const replacement = adr({ feature: 277, date: '2026-12-01', supersedes: ['0022'], body: '# 0046 — Hold one graph\n' });

test('a pull request adds an ADR for its own feature', () => {
  assert.deepEqual(checkAdrChange({ path: P46, baseText: null, headText: adr({ feature: 277 }), features: [277], findAdr: finder({}) }), []);
});

test('a pull request cannot add an ADR for another feature', () => {
  const reasons = checkAdrChange({ path: P46, baseText: null, headText: adr({ feature: 145 }), features: [277], findAdr: finder({}) });
  assert.match(reasons.join('\n'), /feature is 145, expected #277/);
});

test('a feature changes its own ADR freely', () => {
  const reasons = checkAdrChange({ path: P22, baseText: adr(), headText: adr({ body: '# 0022 — Reworded\n' }), features: [145], findAdr: finder({}) });
  assert.deepEqual(reasons, []);
});

test('another feature retires an ADR it supersedes', () => {
  const headText = adr({ status: 'superseded', by: '0046' });
  const reasons = checkAdrChange({ path: P22, baseText: adr(), headText, features: [277], findAdr: finder({ '0046': replacement }) });
  assert.deepEqual(reasons, []);
});

test('another feature deprecates an ADR', () => {
  const reasons = checkAdrChange({ path: P22, baseText: adr(), headText: adr({ status: 'deprecated' }), features: [277], findAdr: finder({}) });
  assert.deepEqual(reasons, []);
});

test('a retirement names a replacement that supersedes it', () => {
  const headText = adr({ status: 'superseded', by: '0046' });
  const unrelated = adr({ feature: 277, body: '# 0046 — Hold one graph\n' });
  const missing = checkAdrChange({ path: P22, baseText: adr(), headText, features: [277], findAdr: finder({}) });
  assert.match(missing.join('\n'), /there is no ADR 0046/);
  const unlisted = checkAdrChange({ path: P22, baseText: adr(), headText, features: [277], findAdr: finder({ '0046': unrelated }) });
  assert.match(unlisted.join('\n'), /ADR 0046 does not list 0022 in its supersedes/);
});

test('another feature changes nothing else in an ADR it retires', () => {
  const findAdr = finder({ '0046': replacement });
  const body = checkAdrChange({ path: P22, baseText: adr(), headText: adr({ status: 'superseded', by: '0046', body: '# 0022 — Superseded\n' }), features: [277], findAdr });
  assert.match(body.join('\n'), /belongs to feature #145.*change nothing below its frontmatter/);
  const date = checkAdrChange({ path: P22, baseText: adr(), headText: adr({ status: 'deprecated', date: '2026-12-03' }), features: [277], findAdr });
  assert.match(date.join('\n'), /its date must stay 2026-11-21/);
  const owner = checkAdrChange({ path: P22, baseText: adr(), headText: adr({ status: 'deprecated', feature: 277 }), features: [277], findAdr });
  assert.match(owner.join('\n'), /feature is 277, expected #145/);
  const untouched = checkAdrChange({ path: P22, baseText: adr(), headText: adr({ body: '# 0022 — Reworded\n' }), features: [277], findAdr });
  assert.match(untouched.join('\n'), /change nothing below its frontmatter/);
});

test('another feature cannot revive or re-point a retired ADR', () => {
  const findAdr = finder({ '0046': replacement, '0047': adr({ feature: 277, supersedes: ['0022'] }) });
  const revived = checkAdrChange({ path: P22, baseText: adr({ status: 'deprecated' }), headText: adr({ status: 'accepted' }), features: [277], findAdr });
  assert.match(revived.join('\n'), /status can only move from deprecated to superseded/);
  const repointed = checkAdrChange({ path: P22, baseText: adr({ status: 'superseded', by: '0046' }), headText: adr({ status: 'superseded', by: '0047' }), features: [277], findAdr });
  assert.match(repointed.join('\n'), /already superseded/);
});

test('an ADR with no frontmatter on the base branch is backfilled outside a phase first', () => {
  const reasons = checkAdrChange({ path: P22, baseText: '# 0022 — Keep\n\n- **Status:** accepted\n', headText: adr({ status: 'deprecated' }), features: [277], findAdr: finder({}) });
  assert.match(reasons.join('\n'), /no frontmatter on the base branch.*pull request of its own/);
});

test('a new supersedes entry needs the earlier ADR retired in the same pull request', () => {
  const stillAccepted = checkAdrChange({ path: P46, baseText: null, headText: replacement, features: [277], findAdr: finder({ '0022': adr() }) });
  assert.match(stillAccepted.join('\n'), /set ADR 0022's status to superseded and its superseded-by to 0046/);
  const retired = checkAdrChange({ path: P46, baseText: null, headText: replacement, features: [277], findAdr: finder({ '0022': adr({ status: 'superseded', by: '0046' }) }) });
  assert.deepEqual(retired, []);
  const existing = checkAdrChange({ path: P46, baseText: replacement, headText: replacement.replace('Hold one graph', 'Hold one loaded graph'), features: [277], findAdr: finder({ '0022': adr() }) });
  assert.deepEqual(existing, [], 'an entry already on the base branch is not rechecked');
});

const SLUG = 'rearrange-and-save-graph-layout';
const vision = (link) => `---\nfeature: 305\nslug: ${SLUG}\nphase: po\n---\n\n# Vision\n\nSee [ADR 0022](../../adr/${link}).\n`;

function repo(files) {
  const dir = mkdtempSync(join(tmpdir(), 'feature-adr-'));
  const git = (...args) => execFileSync('git', args, { cwd: dir, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  const write = (entries) => {
    for (const [path, text] of Object.entries(entries)) {
      mkdirSync(dirname(join(dir, path)), { recursive: true });
      writeFileSync(join(dir, path), text);
    }
  };
  git('init', '-q', '-b', 'main');
  git('config', 'user.email', 'test@example.invalid');
  git('config', 'user.name', 'Test');
  write(files);
  git('add', '-A');
  git('commit', '-q', '-m', 'base');
  git('checkout', '-q', '-b', 'work');
  return { dir, write, git, cleanup: () => rmSync(dir, { recursive: true, force: true }) };
}

const runCheck = (dir) => {
  const lines = [];
  const gh = { loadFeature: () => ({ slug: SLUG }) };
  const code = main(['check-frontmatter', '--feature', '305', '--base', 'main'], { gh, out: (l) => lines.push(l), cwd: dir });
  return { code, text: lines.join('\n') };
};

test('check-frontmatter lets an artefact link an earlier ADR it does not change (#285)', (t) => {
  const r = repo({
    'docs/adr/0022-keep-view-state.md': '# 0022 — Keep\n\n- **Status:** accepted\n',
    'docs/adr/0047-place-nodes.md': adr({ feature: 277, body: '# 0047 — Place\n' }),
  });
  t.after(r.cleanup);
  r.write({ [`docs/features/${SLUG}/01-vision.md`]: vision('0022-keep-view-state.md') + 'And [0047](../../adr/0047-place-nodes.md).\n' });
  assert.deepEqual(runCheck(r.dir), { code: 0, text: 'frontmatter: ok' });
});

test('check-frontmatter checks ADRs the branch changes, committed or not (#290)', (t) => {
  const r = repo({ [P22]: adr(), [`docs/features/${SLUG}/01-vision.md`]: vision('0022-keep-view-state.md') });
  t.after(r.cleanup);
  r.write({ [P22]: adr({ body: '# 0022 — Rewritten by #305\n' }) });
  const edited = runCheck(r.dir);
  assert.equal(edited.code, 2);
  assert.match(edited.text, /belongs to feature #145/);

  r.write({ [P22]: adr({ status: 'superseded', by: '0050' }), 'docs/adr/0050-save-arrangements.md': adr({ feature: 305, supersedes: ['0022'], body: '# 0050 — Save\n' }) });
  assert.deepEqual(runCheck(r.dir), { code: 0, text: 'frontmatter: ok' });
  r.git('add', '-A');
  r.git('commit', '-q', '-m', 'retire 0022');
  assert.deepEqual(runCheck(r.dir), { code: 0, text: 'frontmatter: ok' });
});

test('check-frontmatter still checks unchanged ADRs that name the feature', (t) => {
  const r = repo({ 'docs/adr/0050-save-arrangements.md': '---\nstatus: maybe\ndate: 2026-12-03\nfeature: 305\n---\n\n# 0050\n' });
  t.after(r.cleanup);
  const result = runCheck(r.dir);
  assert.equal(result.code, 2);
  assert.match(result.text, /status is maybe/);
});

test('check-frontmatter explains a missing base ref', (t) => {
  const r = repo({ 'README.md': 'x\n' });
  t.after(r.cleanup);
  const lines = [];
  const code = main(['check-frontmatter', '--feature', '305', '--base', 'nope'], { gh: { loadFeature: () => ({ slug: SLUG }) }, out: (l) => lines.push(l), cwd: r.dir });
  assert.equal(code, 1);
  assert.match(lines.join('\n'), /cannot find where this branch leaves nope.*--base/);
});

test('gate-pr reads base ADRs from the checkout and head ADRs from the pull request (#290)', (t) => {
  const r = repo({ [P22]: adr(), 'docs/adr/0023-render.md': adr({ body: '# 0023 — Render\n' }) });
  t.after(r.cleanup);
  const head = {
    [P22]: adr({ status: 'superseded', by: '0050' }),
    'docs/adr/0050-save-arrangements.md': adr({ feature: 305, supersedes: ['0022'], body: '# 0050 — Save\n' }),
  };
  const read = [];
  const gh = { readPrFile: (path, sha) => { read.push(`${path}@${sha}`); if (!(path in head)) throw new Error('404'); return head[path]; } };
  const pr = { files: Object.keys(head), deleted: [], headSha: 'abc' };
  assert.deepEqual(prFrontmatterReasons(pr, new Map(), [305], gh, r.dir), []);
  assert.deepEqual([...new Set(read)].sort(), read.sort(), 'each head file is read once');

  head[P22] = adr({ body: '# 0022 — Rewritten\n' });
  const reasons = prFrontmatterReasons(pr, new Map(), [305], gh, r.dir);
  assert.match(reasons.join('\n'), /belongs to feature #145/);
  assert.match(reasons.join('\n'), /set ADR 0022's status to superseded and its superseded-by to 0050/);
});
