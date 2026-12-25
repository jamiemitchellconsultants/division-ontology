// Proves that the recorded corpus differs from a Git revision only in identities: commits, blob ids and digests.
//   node test/impact-corpus/compare.mjs <revision>
// With --rewrite <file>, also replaces the old identities in a stored input, such as the pilot's schema 1 record.
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';

const [revision, flag, stored] = process.argv.slice(2);
if (!revision || (flag && (flag !== '--rewrite' || !stored))) throw new Error('usage: node test/impact-corpus/compare.mjs <revision> [--rewrite <file>]');
const git = (...args) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 1 << 28 });
const IDENTITY = /\b(?:[0-9a-f]{64}|[0-9a-f]{40})\b/g;
const files = (text) => text.split('\n').filter((path) => /^test\/impact-corpus\/[^/]+\/(?:expected|inputs)\/|\/steps\.json$/.test(path));
const before = files(git('ls-tree', '-r', '--name-only', revision, 'test/impact-corpus')), after = files(git('ls-files', '--cached', '--others', '--exclude-standard', 'test/impact-corpus')).filter((path) => existsSync(path));
const problems = [], forward = new Map(), backward = new Map();
for (const path of new Set([...before, ...after])) {
  if (!before.includes(path) || !after.includes(path)) { problems.push(`${path}: ${before.includes(path) ? 'removed' : 'added'}`); continue; }
  const old = git('show', `${revision}:${path}`), now = readFileSync(path, 'utf8');
  if (old.replace(IDENTITY, '#') !== now.replace(IDENTITY, '#')) { problems.push(`${path}: differs in more than identities`); continue; }
  const next = now.match(IDENTITY) ?? [];
  (old.match(IDENTITY) ?? []).forEach((value, index) => {
    for (const [map, from, to] of [[forward, value, next[index]], [backward, next[index], value]]) {
      if (!map.has(from)) map.set(from, to);
      else if (map.get(from) !== to) problems.push(`${path}: ${from} maps to both ${map.get(from)} and ${to}`);
    }
  });
}
const changed = [...forward].filter(([from, to]) => from !== to);
console.log(`${after.length} files, ${forward.size} identities, ${changed.length} changed`);
for (const problem of problems) console.log(problem);
if (stored) writeFileSync(stored, readFileSync(stored, 'utf8').replace(IDENTITY, (value) => forward.get(value) ?? value));
process.exitCode = problems.length ? 1 : 0;
