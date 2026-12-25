import test from 'node:test';
import assert from 'node:assert/strict';
import { chmod, mkdir, mkdtemp, rm, symlink, writeFile } from 'node:fs/promises';
import { statSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { tmpdir } from 'node:os';
import { setup, teardown } from './fixtures/representative/setup.mjs';
import { activate, baseComposeFile, composeArgs, composeFiles, parseArgs, publish } from '../src/workspace/publish.mjs';

const digest = 'a'.repeat(64);
const pending = { status: 1, stdout: '', stderr: 'snapshotIndexPending: The staged snapshot is waiting.\n' };

function fakeDocker(results = () => ({ status: 0, stdout: '', stderr: '' })) {
  const calls = [];
  const runner = async args => {
    calls.push(args);
    return results(args, calls.length);
  };
  return { calls, runner, steps: () => calls.map(args => args.slice(args.indexOf('publisher') + 1)) };
}

const quiet = { env: {}, sleep: async () => {}, interval: 0 };

test('activation retries while the search index is pending, then succeeds', async () => {
  const docker = fakeDocker((args, n) => (n < 3 ? pending : { status: 0, stdout: '', stderr: '' }));
  const slept = [];
  assert.equal(await activate(digest, { ...quiet, runner: docker.runner, sleep: async ms => slept.push(ms), interval: 7 }),
    digest);
  assert.equal(docker.calls.length, 3);
  assert.deepEqual(slept, [7, 7]);
  assert.deepEqual(docker.steps(), Array(3).fill(['activate', digest]));
});

test('activation gives up after the configured attempts', async () => {
  const docker = fakeDocker(() => pending);
  await assert.rejects(activate(digest, { ...quiet, runner: docker.runner, env: { WORKSPACE_ACTIVATE_ATTEMPTS: '4' } }),
    /after 4 attempts/);
  assert.equal(docker.calls.length, 4);
});

test('activation does not retry any other failure', async () => {
  const docker = fakeDocker(() => ({ status: 1, stdout: '', stderr: 'snapshotNotFound: no such snapshot\n' }));
  await assert.rejects(activate(digest, { ...quiet, runner: docker.runner }), /exit code 1/);
  assert.equal(docker.calls.length, 1);
});

test('activation refuses a malformed digest before calling docker', async () => {
  const docker = fakeDocker();
  await assert.rejects(activate('not-a-digest', { ...quiet, runner: docker.runner }), /64-character/);
  assert.equal(docker.calls.length, 0);
});

test('compose arguments honour the project name, extra files and COMPOSE_FILE', () => {
  const files = composeFiles({ extra: ['overlay.yml'], env: { COMPOSE_FILE: [baseComposeFile, 'env.yml'].join(process.platform === 'win32' ? ';' : ':') } });
  assert.deepEqual(files, [baseComposeFile, resolve('overlay.yml'), resolve('env.yml')]);
  assert.deepEqual(composeArgs({ files: [baseComposeFile], projectName: 'p' }),
    ['compose', '-f', baseComposeFile, '--project-name', 'p']);
  assert.deepEqual(composeArgs({ files: [baseComposeFile], projectName: undefined }), ['compose', '-f', baseComposeFile]);
});

test('argument parsing accepts each publish form and rejects mixtures', () => {
  assert.equal(parseArgs(['activate', digest]).command, 'activate');
  assert.equal(parseArgs(['--bundle', 'b', '--manifest', digest, '--stage-only']).stageOnly, true);
  const division = parseArgs(['--division-root', 'd', '--catalog-commit', 'c', '--compose-file', 'x.yml']);
  assert.equal(division.catalogCommit, 'c');
  assert.deepEqual(division.composeFiles, ['x.yml']);
  assert.throws(() => parseArgs(['--bundle', 'b']), /go together/);
  assert.throws(() => parseArgs(['--catalog-commit', 'c']), /need --division-root/);
  assert.throws(() => parseArgs(['activate', digest, '--stage-only']), /unknown/);
  assert.throws(() => parseArgs(['--bundle']), /missing value/);
  assert.throws(() => parseArgs(['--division-root', 'd', '--checkout', 'o/r=/abs']), /unknown or repeated argument --checkout/);
});

test('publishing a division stages it, and stage-only leaves the active snapshot alone', async () => {
  const parent = await mkdtemp(join(tmpdir(), 'workspace-publish-'));
  const root = join(parent, 'fixture');
  try {
    const fixture = await setup(root);
    const staged = fakeDocker();
    const id = await publish({ ...quiet, runner: staged.runner, projectName: 'demo-project', stageOnly: true,
      divisionRoot: fixture.divisionRoot, registryCommit: fixture.commit });
    assert.match(id, /^[a-f0-9]{64}$/);
    assert.deepEqual(staged.steps(), [['bucket-init'], ['upload', '/bundle'], ['stage', id]]);
    const upload = staged.calls[1];
    assert.match(upload[upload.indexOf('-v') + 1], /:\/bundle:ro$/);
    assert.ok(staged.calls.every(args => args.includes('--project-name') && args.includes('demo-project')));

    const full = fakeDocker();
    assert.equal(await publish({ ...quiet, runner: full.runner, divisionRoot: fixture.divisionRoot,
      registryCommit: fixture.commit }), id);
    assert.deepEqual(full.steps().at(-1), ['activate', id]);
  } finally {
    try { teardown(root); } catch (error) { if (error.code !== 'ENOENT') throw error; }
    await rm(parent, { recursive: true, force: true });
  }
});

test('a built bundle must contain its manifest', async () => {
  const docker = fakeDocker();
  await assert.rejects(publish({ ...quiet, runner: docker.runner, bundle: tmpdir(), manifest: digest }), /Supply a bundle/);
  assert.equal(docker.calls.length, 0);
});

test('staging makes a supplied bundle folder readable by the publisher before mounting it',
  { skip: process.platform === 'win32' }, async () => {
    const bundle = await mkdtemp(join(tmpdir(), 'workspace-bundle-'));
    try {
      await mkdir(join(bundle, 'manifests'));
      await writeFile(join(bundle, 'manifests', `${digest}.json`), '{}\n');
      await chmod(join(bundle, 'manifests', `${digest}.json`), 0o644);
      await chmod(join(bundle, 'manifests'), 0o755);
      await chmod(bundle, 0o700);
      let mounted;
      const docker = fakeDocker(args => {
        if (args.includes('upload')) mounted = statSync(bundle).mode & 0o777;
        return { status: 0, stdout: '', stderr: '' };
      });
      await publish({ ...quiet, runner: docker.runner, bundle, manifest: digest, stageOnly: true });
      assert.equal(mounted, 0o755);
    } finally {
      await rm(bundle, { recursive: true, force: true });
    }
  });

async function suppliedBundle(run) {
  const parent = await mkdtemp(join(tmpdir(), 'workspace-bundle-'));
  const bundle = join(parent, 'bundle');
  try {
    for (const folder of ['blobs', 'manifests']) {
      await mkdir(join(bundle, folder), { recursive: true });
      await chmod(join(bundle, folder), 0o755);
    }
    for (const file of [join('blobs', 'b'.repeat(64)), join('manifests', `${digest}.json`)]) {
      await writeFile(join(bundle, file), '{}\n');
      await chmod(join(bundle, file), 0o644);
    }
    await chmod(bundle, 0o755);
    await run(bundle, parent);
  } finally {
    await rm(parent, { recursive: true, force: true });
  }
}

test('staging refuses a supplied bundle with a file other users cannot read, before calling docker',
  { skip: process.platform === 'win32' }, () => suppliedBundle(async bundle => {
    await chmod(join(bundle, 'manifests', `${digest}.json`), 0o600);
    const docker = fakeDocker();
    await assert.rejects(publish({ ...quiet, runner: docker.runner, bundle, manifest: digest, stageOnly: true }),
      error => error.message.includes(`manifests/${digest}.json`) && /0644/.test(error.message));
    assert.equal(docker.calls.length, 0);
  }));

test('staging refuses a supplied bundle with a folder other users cannot search, before calling docker',
  { skip: process.platform === 'win32' }, () => suppliedBundle(async bundle => {
    await chmod(join(bundle, 'blobs'), 0o750);
    const docker = fakeDocker();
    await assert.rejects(publish({ ...quiet, runner: docker.runner, bundle, manifest: digest, stageOnly: true }),
      error => /\bblobs\b/.test(error.message) && /0755/.test(error.message));
    assert.equal(docker.calls.length, 0);
  }));

test('staging accepts a readable supplied bundle without following its symlinks',
  { skip: process.platform === 'win32' }, () => suppliedBundle(async (bundle, parent) => {
    const outside = join(parent, 'outside');
    await mkdir(outside);
    await writeFile(join(outside, 'secret'), 'secret\n');
    await chmod(join(outside, 'secret'), 0o600);
    await chmod(outside, 0o700);
    await symlink(outside, join(bundle, 'blobs', 'elsewhere'));
    const docker = fakeDocker();
    assert.equal(await publish({ ...quiet, runner: docker.runner, bundle, manifest: digest, stageOnly: true }), digest);
    assert.deepEqual(docker.steps(), [['bucket-init'], ['upload', '/bundle'], ['stage', digest]]);
    assert.equal(statSync(outside).mode & 0o777, 0o700);
  }));

test('the built-in sample publishes without a division root', async () => {
  const docker = fakeDocker();
  const id = await publish({ ...quiet, runner: docker.runner });
  assert.deepEqual(docker.steps(), [['bucket-init'], ['upload', '/bundle'], ['stage', id], ['activate', id]]);
});
