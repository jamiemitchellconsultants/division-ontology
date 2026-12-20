import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { classifyRefresh } from './refresh-policy.mjs';

/**
 * Lists the sources whose usage status or record count differs between two dist/usage.json texts.
 * @param {string|null} previousText The committed projection, or null when there is none.
 * @param {string} nextText The freshly built projection.
 * @returns {{id: string, before: string, after: string}[]} One row per changed source, by id.
 */
export function usageChanges(previousText, nextText) {
  const read = (text) => new Map((text ? JSON.parse(text).sources : []).map((s) => [s.id, `${s.status}${s.stale ? ', stale' : ''} (${s.records.length})`]));
  const before = read(previousText), after = read(nextText);
  const ids = [...new Set([...before.keys(), ...after.keys()])].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  return ids.filter((id) => before.get(id) !== after.get(id)).map((id) => ({ id, before: before.get(id) ?? '—', after: after.get(id) ?? '—' }));
}

export function renderRefreshBody({ catalog, mode, reasons, fingerprint, usageChanges: changes = [] }) {
  if (!/^[0-9a-f]{12}$/.test(fingerprint)) throw new Error('fingerprint must be 12 lowercase hex characters');
  const lines = [
    '## Catalog refresh', '',
    `Status: **${mode === 'automatic' ? 'automatic' : 'steward review required'}**. Generated files are checked against a fresh build from the configured source refs.`, '',
    '| Source | Commit | Concepts |', '| --- | --- | ---: |',
    ...catalog.sources.map((source) => `| ${source.id} | \`${source.commit}\` | ${source.conceptCount} |`), '',
  ];
  if (catalog.importStatus?.length) {
    const commit = (value) => value ? `\`${value.slice(0, 12)}\`` : '—';
    lines.push('### Import status', '', '| Source | Status | Published commit | Reason |', '| --- | --- | --- | --- |',
      ...catalog.importStatus.map((item) => `| ${item.source} | ${item.status} | ${commit(item.publishedCommit)} | ${item.reason ? `\`${`${item.reason.code}: ${item.reason.detail}`.replace(/`/g, "'").replace(/\|/g, '\\|')}\`` : ''} |`), '');
  }
  if (changes.length) {
    lines.push('### Usage', '', '| Source | Before (records) | After (records) |', '| --- | --- | --- |',
      ...changes.map((change) => `| ${change.id} | ${change.before} | ${change.after} |`), '');
  }
  if (reasons.length) lines.push('Review reasons:', '', ...reasons.map((reason) => `- ${reason}`), '');
  lines.push(`AI-Fingerprint: sha256:${fingerprint}`, '');
  return lines.join('\n');
}

function committed(root, path) { return execFileSync('git', ['show', `HEAD:${path}`], { cwd: root, encoding: 'utf8' }); }
function committedOrNull(root, path) {
  try { return execFileSync('git', ['show', `HEAD:${path}`], { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }); } catch { return null; }
}

// Changed, deleted and new files under dist/, so the first dist/usage.json is proposed too (ADR 0063).
export function changedDistPaths(root) {
  return execFileSync('git', ['status', '--porcelain', '--untracked-files=all', '--', 'dist/'], { cwd: root, encoding: 'utf8' })
    .split('\n').filter(Boolean).map((line) => line.slice(3)).sort();
}

export function prepareRefreshBody(root, bodyPath) {
  const changedPaths = changedDistPaths(root);
  if (!changedPaths.length) return 'none';
  const nextCatalog = JSON.parse(readFileSync(join(root, 'dist/catalog.json'), 'utf8'));
  const result = classifyRefresh({
    previousCatalog: JSON.parse(committed(root, 'dist/catalog.json')),
    nextCatalog,
    previousNQuads: committed(root, 'dist/combined.nq'),
    nextNQuads: readFileSync(join(root, 'dist/combined.nq'), 'utf8'),
    changedPaths,
  });
  const changes = usageChanges(committedOrNull(root, 'dist/usage.json'), readFileSync(join(root, 'dist/usage.json'), 'utf8'));
  writeFileSync(bodyPath, renderRefreshBody({ catalog: nextCatalog, ...result, fingerprint: '000000000000', usageChanges: changes }));
  return result.mode;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [command, bodyPath, fingerprint] = process.argv.slice(2);
  if (command === 'prepare') console.log(prepareRefreshBody(process.cwd(), bodyPath));
  else if (command === 'finalize') {
    const body = readFileSync(bodyPath, 'utf8');
    writeFileSync(bodyPath, body.replace(/^AI-Fingerprint: sha256:[0-9a-f]{12}$/m, `AI-Fingerprint: sha256:${fingerprint}`));
  } else throw new Error('usage: refresh-body.mjs prepare|finalize body-path [fingerprint]');
}
