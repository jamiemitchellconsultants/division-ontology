import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { chmodSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { composeArgs, publish } from '../../../src/workspace/publish.mjs';

const state = resolve(process.env.WORKSPACE_DEMO_DIR || join(tmpdir(), 'division-workspace-demo'));
const envFile = join(state, 'demo.env');
const marker = join(state, '.division-workspace-demo');

function compose(...args) {
  execFileSync('docker', [...composeArgs({ projectName: process.env.COMPOSE_PROJECT_NAME }), ...args], { stdio: 'inherit' });
}

function loadState() {
  if (!existsSync(marker) || !existsSync(envFile)) throw new Error(`No demo workspace found at ${state}.`);
  for (const line of readFileSync(envFile, 'utf8').split(/\r?\n/)) {
    const split = line.indexOf('=');
    if (split > 0) process.env[line.slice(0, split)] = line.slice(split + 1);
  }
}

// Refuse to touch any compose project or volume that this script did not name.
function checkProject() {
  const name = process.env.COMPOSE_PROJECT_NAME;
  if (!/^workspace-demo-[a-f0-9]{10}$/.test(name ?? '')) throw new Error('Unexpected compose project name.');
  const config = JSON.parse(execFileSync('docker', [...composeArgs({ projectName: name }), 'config', '--format', 'json'],
    { encoding: 'utf8' }));
  const owned = Object.values(config.volumes ?? {}).every(volume => volume.external !== true && volume.name.startsWith(name + '_'));
  if (config.name !== name || !owned) throw new Error('The compose project does not belong to this demo.');
}

function printAccess() {
  process.stdout.write(`\nWorkspace: http://workspace.localhost:${process.env.WORKSPACE_PORT}\n` +
    'Sign in as workspace-manager (edit) or workspace-reader (read only).\n' +
    `Passwords: WORKSPACE_DEV_MANAGER_PASSWORD and WORKSPACE_DEV_READER_PASSWORD in ${envFile}\n` +
    'Remove everything with: npm run demo:down\n');
}

async function up() {
  if (existsSync(state)) throw new Error(`A demo already exists at ${state}. Run npm run demo:down first.`);
  mkdirSync(state, { recursive: true, mode: 0o700 });
  chmodSync(state, 0o700);
  writeFileSync(marker, '');
  const secret = () => randomBytes(24).toString('hex');
  const lines = [`COMPOSE_PROJECT_NAME=workspace-demo-${randomBytes(5).toString('hex')}`,
    `WORKSPACE_PORT=${process.env.WORKSPACE_PORT || 8087}`,
    ...['DB_ADMIN', 'DB_API', 'DB_PUBLISHER', 'DB_INDEXER', 'MINIO_ROOT', 'DEV_MANAGER', 'DEV_READER']
      .map(name => `WORKSPACE_${name}_PASSWORD=${secret()}`)];
  writeFileSync(envFile, lines.join('\n') + '\n', { mode: 0o600 });
  loadState();
  checkProject();
  compose('up', '--build', '-d', '--wait');
  await publish({ profile: process.env.DIVISION_FIXTURE_PROFILE || 'demo' });
  printAccess();
}

function down() {
  loadState();
  checkProject();
  compose('down', '--volumes', '--rmi', 'local', '--timeout', '10');
  rmSync(state, { recursive: true, force: true });
  process.stdout.write(`Removed the demo workspace, its data volumes, its built images and ${state}.\n`);
}

function status() {
  loadState();
  checkProject();
  compose('ps');
  printAccess();
}

const commands = { up, down, status };
const command = commands[process.argv[2]];
if (!command) {
  process.stderr.write('Usage: demo.mjs up|down|status\n');
  process.exitCode = 2;
} else {
  try {
    await command();
  } catch (error) {
    process.stderr.write(`${error.message}\n`);
    process.exitCode = 1;
  }
}
