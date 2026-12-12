import { spawn, execFileSync } from 'node:child_process';
import { chmodSync, existsSync, lstatSync, mkdtempSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, isAbsolute, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';
import { buildBundle, writeBundle } from './bundle.mjs';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
export const baseComposeFile = join(root, 'deploy/workspace/local/compose.yml');
const digestPattern = /^[a-f0-9]{64}$/;

// Spawns docker without a shell, so the same call works on macOS, Linux and Windows.
export function dockerRunner({ echo = process.stderr, env = process.env } = {}) {
  return args => new Promise((resolvePromise, reject) => {
    const child = spawn('docker', args, { stdio: ['ignore', 'pipe', 'pipe'], env, shell: false });
    let stdout = '';
    let stderr = '';
    child.stdout.on('data', chunk => { stdout += chunk; echo?.write(chunk); });
    child.stderr.on('data', chunk => { stderr += chunk; echo?.write(chunk); });
    child.on('error', reject);
    child.on('close', status => resolvePromise({ status, stdout, stderr }));
  });
}

export function composeFiles({ extra = [], env = process.env } = {}) {
  const fromEnv = (env.COMPOSE_FILE ?? '').split(env.COMPOSE_PATH_SEPARATOR || delimiter).filter(Boolean);
  const files = [baseComposeFile];
  for (const file of [...extra, ...fromEnv].map(file => resolve(file))) {
    if (!files.includes(file)) files.push(file);
  }
  return files;
}

export function composeArgs({ files = composeFiles(), projectName = process.env.COMPOSE_PROJECT_NAME } = {}) {
  return ['compose', ...files.flatMap(file => ['-f', file]), ...(projectName ? ['--project-name', projectName] : [])];
}

function context(options) {
  const env = options.env ?? process.env;
  const attempts = options.attempts ?? Number(env.WORKSPACE_ACTIVATE_ATTEMPTS || 40);
  if (!Number.isInteger(attempts) || attempts < 1) throw new Error('activation attempts must be a positive integer');
  const compose = composeArgs({ files: composeFiles({ extra: options.composeFiles, env }),
    projectName: options.projectName ?? env.COMPOSE_PROJECT_NAME });
  const runner = options.runner ?? dockerRunner({ env });
  return {
    attempts,
    interval: options.interval ?? 3000,
    sleep: options.sleep ?? delay,
    publisher: (args, volumes = []) => runner([...compose, 'run', '--rm', '--no-deps', '-T', ...volumes, 'publisher', ...args])
  };
}

async function required(result, step) {
  const { status, stderr } = await result;
  if (status !== 0) throw Object.assign(new Error(`publisher ${step} failed with exit code ${status}`), { stderr });
}

function checkDigest(digest) {
  if (!digestPattern.test(digest ?? '')) throw new Error('Supply a 64-character manifest digest.');
}

// Retries while the publisher reports that the staged snapshot's search index is still building.
export async function activate(digest, options = {}) {
  checkDigest(digest);
  const { attempts, interval, sleep, publisher } = context(options);
  for (let attempt = 1; ; attempt++) {
    const { status, stdout, stderr } = await publisher(['activate', digest]);
    if (status === 0) return digest;
    const pending = /^snapshotIndexPending:/m.test(stdout + '\n' + stderr);
    if (!pending || attempt === attempts) {
      throw Object.assign(new Error(pending
        ? `snapshot ${digest} still waiting for its search index after ${attempts} attempts`
        : `publisher activate failed with exit code ${status}`), { stderr });
    }
    await sleep(interval);
  }
}

// Throws on the first folder inside the bundle that other users cannot read and search, or file they
// cannot read. It never changes a supplied bundle's contents: they may belong to someone else, sit on a
// read-only mount, or be reached through symlinks, so it uses lstat and does not follow symlinks.
function checkReadable(directory, relative = '') {
  for (const name of readdirSync(join(directory, relative)).sort()) {
    const path = relative ? `${relative}/${name}` : name;
    const stats = lstatSync(join(directory, path));
    const mode = stats.mode & 0o7777;
    const octal = mode.toString(8).padStart(4, '0');
    if (stats.isDirectory()) {
      if ((mode & 0o005) !== 0o005) {
        throw new Error(`Bundle folder ${path} (mode ${octal}) must be readable and searchable by other users, ` +
          'for example mode 0755, so the publisher container can read it on Linux.');
      }
      checkReadable(directory, path);
    } else if (stats.isFile() && (mode & 0o004) !== 0o004) {
      throw new Error(`Bundle file ${path} (mode ${octal}) must be readable by other users, ` +
        'for example mode 0644, so the publisher container can read it on Linux.');
    }
  }
}

export async function stage({ bundle, manifest, ...options }) {
  checkDigest(manifest);
  const directory = resolve(bundle);
  if (!existsSync(join(directory, 'manifests', `${manifest}.json`))) {
    throw new Error('Supply a bundle and its manifest digest.');
  }
  // The publisher container runs as its own user, so on Linux it needs read and search on the mounted folder.
  const mode = statSync(directory).mode & 0o7777;
  if ((mode & 0o055) !== 0o055) chmodSync(directory, mode | 0o055);
  // Windows has no POSIX modes; Docker Desktop shares the folder without them.
  if (process.platform !== 'win32') checkReadable(directory);
  const { publisher } = context(options);
  await required(publisher(['bucket-init']), 'bucket-init');
  await required(publisher(['upload', '/bundle'], ['-v', `${directory}:/bundle:ro`]), 'upload');
  await required(publisher(['stage', manifest]), 'stage');
  return manifest;
}

async function sampleBundle(directory, profile) {
  const { setup } = await import('../../test/fixtures/representative/setup.mjs');
  const { divisionRoot, commit, checkouts } = await setup(join(directory, 'checkouts'), { profile });
  return { divisionRoot, catalogCommit: commit, registryCommit: commit, checkouts };
}

// Publishes one of: a built bundle ({ bundle, manifest }), a division root with its source checkouts
// ({ divisionRoot, checkouts, catalogCommit?, registryCommit? }), or the built-in sample data (neither).
// Returns the manifest digest. With stageOnly the active snapshot is left unchanged.
export async function publish(options = {}) {
  const { bundle, manifest, divisionRoot, stageOnly = false } = options;
  if (bundle || manifest) {
    if (divisionRoot) throw new Error('Supply either a built bundle or a division root, not both.');
    await stage(options);
    return stageOnly ? manifest : activate(manifest, options);
  }
  const temporary = mkdtempSync(join(tmpdir(), 'workspace-publish-'));
  try {
    let source;
    if (divisionRoot) {
      const catalogCommit = options.catalogCommit ??
        execFileSync('git', ['rev-parse', 'HEAD'], { cwd: divisionRoot, encoding: 'utf8' }).trim();
      source = { divisionRoot: resolve(divisionRoot), catalogCommit, registryCommit: options.registryCommit ?? null,
        checkouts: new Map(options.checkouts ?? []) };
    } else {
      const env = options.env ?? process.env;
      source = await sampleBundle(temporary, options.profile ?? (env.DIVISION_FIXTURE_PROFILE || 'standard'));
    }
    const built = buildBundle(source);
    const directory = join(temporary, 'bundle');
    writeBundle(built, directory);
    return await publish({ ...options, divisionRoot: undefined, bundle: directory, manifest: built.id });
  } finally {
    rmSync(temporary, { recursive: true, force: true });
  }
}

const usage = `Usage:
  workspace:publish [options]                                   publish the built-in sample data
  workspace:publish --bundle <dir> --manifest <digest> [options] publish a built bundle
  workspace:publish --division-root <dir> --checkout owner/repo=<abs path> ... [--catalog-commit <sha>] [--registry-commit <sha>] [options]
  workspace:publish activate <digest> [--compose-file <file>]
Options: --stage-only, --compose-file <file> (repeatable)`;

export function parseArgs(argv) {
  const args = { composeFiles: [], checkouts: new Map() };
  const values = new Map([['--bundle', 'bundle'], ['--manifest', 'manifest'], ['--division-root', 'divisionRoot'],
    ['--catalog-commit', 'catalogCommit'], ['--registry-commit', 'registryCommit']]);
  const rest = [...argv];
  if (rest[0] === 'activate') {
    rest.shift();
    args.command = 'activate';
    args.manifest = rest.shift();
  }
  while (rest.length) {
    const flag = rest.shift();
    if (flag === '--stage-only') {
      if (args.command || args.stageOnly) throw new Error(`unknown or repeated argument ${flag}`);
      args.stageOnly = true;
      continue;
    }
    const value = rest.shift();
    if (value === undefined || value.startsWith('--')) throw new Error(`missing value for ${flag}`);
    if (flag === '--compose-file') {
      args.composeFiles.push(value);
    } else if (flag === '--checkout' && !args.command) {
      const split = value.indexOf('=');
      const id = value.slice(0, split);
      const directory = value.slice(split + 1);
      if (split < 1 || !isAbsolute(directory) || args.checkouts.has(id)) {
        throw new Error('--checkout requires a unique owner/repo=/absolute/path');
      }
      args.checkouts.set(id, directory);
    } else if (values.has(flag) && !args.command && !Object.hasOwn(args, values.get(flag))) {
      args[values.get(flag)] = value;
    } else {
      throw new Error(`unknown or repeated argument ${flag}`);
    }
  }
  if (!args.command && Boolean(args.bundle) !== Boolean(args.manifest)) {
    throw new Error('--bundle and --manifest go together');
  }
  if (!args.divisionRoot && (args.checkouts.size || args.catalogCommit || args.registryCommit)) {
    throw new Error('--checkout, --catalog-commit and --registry-commit need --division-root');
  }
  return args;
}

export async function main(argv = process.argv.slice(2), env = process.env) {
  let args;
  try {
    args = parseArgs(argv);
  } catch (error) {
    process.stderr.write(`workspace publish: ${error.message}\n${usage}\n`);
    return 2;
  }
  try {
    const digest = args.command === 'activate' ? await activate(args.manifest, args) : await publish(args);
    const staged = args.stageOnly && args.command !== 'activate';
    if (!staged && env.WORKSPACE_SCENARIO_DIR) writeFileSync(join(env.WORKSPACE_SCENARIO_DIR, 'snapshot'), digest + '\n');
    process.stderr.write(`${staged ? 'Staged' : 'Active'} workspace snapshot ${digest}\n`);
    process.stdout.write(digest + '\n');
    return 0;
  } catch (error) {
    process.stderr.write(`workspace publish: ${error.message}\n`);
    return 1;
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  process.exitCode = await main();
}
