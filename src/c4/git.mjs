import {execFileSync} from 'node:child_process';
import {isAbsolute} from 'node:path';
import {realpathSync} from 'node:fs';
import {InfrastructureError} from '../errors.mjs';

const sha = /^[0-9a-f]{40}$/;
const MIB = 1024 * 1024;
/** The environment variable that sets the git output buffer, in MiB (feature #441, ADR 0064). */
export const GIT_MAX_BUFFER_ENV = 'DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB';
/** The default git output buffer, in MiB: large enough for reference-size source graphs (Q1). */
export const GIT_MAX_BUFFER_DEFAULT_MB = 1024;

/**
 * The git output buffer size in bytes: the default, or the whole number of MiB the environment sets.
 * @param {Record<string, string|undefined>} [env] The environment to read.
 * @returns {number} The buffer size in bytes.
 * @throws {InfrastructureError} When the variable is set to anything but a positive whole number.
 */
export function gitMaxBuffer(env = process.env) {
  const raw = env[GIT_MAX_BUFFER_ENV];
  if (raw === undefined || raw === '') return GIT_MAX_BUFFER_DEFAULT_MB * MIB;
  if (!/^[1-9][0-9]*$/.test(raw)) throw new InfrastructureError(`${GIT_MAX_BUFFER_ENV} must be a positive whole number of MiB`);
  return Number(raw) * MIB;
}

function run(root, args) {
  const maxBuffer = gitMaxBuffer();
  try { return execFileSync('git', args, {cwd:root, encoding:'utf8', stdio:['ignore','pipe','pipe'], maxBuffer}); }
  catch (error) {
    // Output beyond the buffer stays a git failure, which fails the build (ADR 0062); the message says how to raise it.
    if (error?.code === 'ENOBUFS') throw new InfrastructureError(`git output exceeded ${maxBuffer / MIB} MiB; set ${GIT_MAX_BUFFER_ENV} to read larger files`, { cause: error });
    throw error;
  }
}
function commitOk(root, commit) {
  if (!sha.test(commit)) throw new Error('invalid commit');
  try { run(root,['cat-file','-e',`${commit}^{commit}`]); } catch { throw new Error(`unavailable commit ${commit}`); }
}
function safePath(path) {
  if (typeof path !== 'string' || !path || isAbsolute(path) || path.includes('\\') || path.split('/').some(s => !s || s === '.' || s === '..') || /[\x00-\x1f]/.test(path)) throw new Error('unsafe repository path');
}
export function readAtCommit(root, commit, path) {
  commitOk(root,commit); safePath(path);
  const type=run(root,['ls-tree',commit,'--',path]).trim();
  if (!type) return null;
  const line=type.split('\n').find(x => x.endsWith(`\t${path}`));
  if (!line) return null;
  if (!line.startsWith('100644 blob ') && !line.startsWith('100755 blob ')) throw new Error(`unsafe non-file path ${path}`);
  return run(root,['show',`${commit}:${path}`]);
}
export function listAtCommit(root, commit, path) {
  commitOk(root,commit); safePath(path);
  return run(root,['ls-tree','-r','--name-only',commit,'--',path]).split('\n').filter(Boolean).sort();
}
export function verifyCheckout(root, expectedUrl, commit) {
  if (!root || !isAbsolute(root)) throw new Error('missing checkout');
  let top, origin;
  try { top=run(root,['rev-parse','--show-toplevel']).trim(); origin=run(root,['remote','get-url','origin']).trim(); }
  catch { throw new Error('invalid checkout'); }
  if (realpathSync(top)!==realpathSync(root)) throw new Error('checkout must be repository root');
  const normalize = url => url.replace(/\.git\/?$/,'').replace(/\/$/,'').replace(/^git@([^:]+):/,'https://$1/');
  if (normalize(origin)!==normalize(expectedUrl)) throw new Error('checkout origin identity mismatch');
  if (run(root,['status','--porcelain','--untracked-files=normal']).trim()) throw new Error('dirty checkout');
  commitOk(root,commit);
}
