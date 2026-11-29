import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { runSmoke, validateRun } from '../deploy/workspace/verify-working-set.mjs';

test('pins the observed release before checking the protected workspace boundary', async () => {
  const calls = [];
  const fetchImpl = async (url, options = {}) => {
    const path = new URL(url).pathname;
    const authorization = new Headers(options.headers).get('authorization');
    calls.push([new URL(url).origin, path, authorization]);
    if (path === '/health') return Response.json({ status: 'ready' });
    return new Response(null, { status: authorization ? 200 : 401 });
  };
  const options = {
    baseUrl: 'https://workspace.test',
    healthBaseUrl: 'https://workspace-api.test',
    token: 'fixture-token',
    expectedRelease: 'release-a',
    readRelease: async () => 'release-a',
    fetchImpl
  };

  assert.deepEqual(await runSmoke(options), {
    release: 'release-a', healthStatus: 200, readerStatus: 200, anonymousStatus: 401
  });
  assert.deepEqual(calls, [
    ['https://workspace-api.test', '/health', null],
    ['https://workspace.test', '/api/session', 'Bearer fixture-token'],
    ['https://workspace.test', '/api/session', null]
  ]);
  await assert.rejects(runSmoke({ ...options, expectedRelease: 'release-b' }), /release/i);
  assert.equal(calls.length, 3);
});

test('refuses a deployment where the session endpoint allows anonymous access', async () => {
  await assert.rejects(runSmoke({
    baseUrl: 'https://workspace.test',
    token: 'fixture-token',
    expectedRelease: 'release-a',
    readRelease: async () => 'release-a',
    fetchImpl: async url => new URL(url).pathname === '/health'
      ? Response.json({ status: 'ready' }) : new Response('sensitive response', { status: 200 })
  }), error => {
    assert.match(error.message, /anonymous.*401/i);
    assert.doesNotMatch(error.message, /sensitive response|fixture-token/);
    return true;
  });
});

test('rejects a static site fallback at the health URL', async () => {
  await assert.rejects(runSmoke({
    baseUrl: 'https://workspace.test',
    token: 'fixture-token',
    expectedRelease: 'release-a',
    readRelease: async () => 'release-a',
    fetchImpl: async () => new Response('<html>app shell</html>')
  }), /health.*readiness/i);
});

test('rejects a malformed token before creating a request or printing its value', async () => {
  let requested = false;
  await assert.rejects(runSmoke({
    baseUrl: 'https://workspace.test',
    token: 'sentinel-first\nsentinel-second',
    expectedRelease: 'release-a',
    readRelease: async () => 'release-a',
    fetchImpl: async () => {
      requested = true;
      throw new Error('sensitive sentinel-first sentinel-second');
    }
  }), error => {
    assert.match(error.message, /token.*format/i);
    assert.doesNotMatch(error.message, /sentinel/);
    return true;
  });
  assert.equal(requested, false);
});

test('the workspace verifier exposes the working-set smoke command', async () => {
  const server = createServer((request, response) => {
    if (request.url === '/health') {
      response.setHeader('content-type', 'application/json');
      response.end(JSON.stringify({ status: 'ready' }));
      return;
    }
    assert.equal(request.url, '/api/session');
    response.statusCode = request.headers.authorization === 'Bearer fixture-token' ? 200 : 401;
    response.end();
  });
  const directory = await mkdtemp(join(tmpdir(), 'workspace-smoke-test-'));
  try {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    const origin = `http://127.0.0.1:${server.address().port}`;
    const metadata = join(directory, 'release.json');
    await writeFile(metadata, JSON.stringify({ release: 'fixture-release', origin }));
    const { stdout } = await promisify(execFile)('bash', [
      fileURLToPath(new URL('../deploy/workspace/verify.sh', import.meta.url)), 'working-set-smoke'
    ], {
      env: {
        ...process.env,
        WORKSPACE_VERIFY_ORIGIN: origin,
        WORKSPACE_VERIFY_HEALTH_ORIGIN: origin,
        WORKSPACE_VERIFY_ACCESS_TOKEN: 'fixture-token',
        WORKSPACE_VERIFY_APP_VERSION: 'fixture-release',
        WORKSPACE_VERIFY_RELEASE_FILE: metadata
      },
      timeout: 5_000
    });
    assert.deepEqual(JSON.parse(stdout), {
      release: 'fixture-release', healthStatus: 200, readerStatus: 200, anonymousStatus: 401
    });
  } finally {
    server.close();
    await rm(directory, { recursive: true, force: true });
  }
});

const baseline = {
  release: 'baseline',
  environment: 'aws',
  phase: 'baseline',
  fixtureDigest: 'a'.repeat(64),
  profileDigest: 'b'.repeat(64),
  vectorDigest: 'c'.repeat(64),
  dbBudgetBytes: 64 * 1024 ** 2,
  workloads: [{
    requestId: 'baseline-r1',
    case: 'semantic-10000-c1',
    concurrency: 1,
    parameters: { eligible: 10_000, limit: 100 },
    status: 200,
    elapsedMs: 10
  }]
};
const candidate = {
  ...baseline,
  release: 'candidate',
  phase: 'candidate',
  workloads: [{
    ...baseline.workloads[0],
    requestId: 'candidate-r1',
    parameters: { limit: 100, eligible: 10_000 }
  }]
};

test('compares successful candidate runs against the pinned baseline', () => {
  assert.doesNotThrow(() => validateRun(candidate, baseline));
  assert.throws(() => validateRun(candidate), /baseline/i);
  for (const key of ['fixtureDigest', 'profileDigest', 'vectorDigest']) {
    assert.throws(() => validateRun({ ...candidate, [key]: 'd'.repeat(64) }, baseline), /digest/i);
  }
  assert.throws(() => validateRun({ ...candidate, fixtureDigest: 'not-a-digest' }, baseline), /fixture digest/i);
  assert.throws(() => validateRun({ ...candidate, workloads: [] }, baseline), /workload/i);
  assert.throws(() => validateRun(candidate, { ...baseline, dbBudgetBytes: undefined }), /budget/i);
});

test('rejects failed candidate responses and preserves baseline failures as evidence', () => {
  for (const status of [502, null]) {
    const failed = (run) => ({ ...run, workloads: [{ ...run.workloads[0], status }] });
    assert.doesNotThrow(() => validateRun(failed(baseline)));
    assert.throws(() => validateRun(failed(candidate), baseline), /status/i);
  }
});

test('requires comparable workloads and keeps local or simulated results out of AWS evidence', () => {
  const sample = candidate.workloads[0];
  assert.throws(() => validateRun({ ...candidate, environment: 'local' }, baseline), /environment/i);
  assert.throws(() => validateRun({ ...candidate, simulated: true }, baseline), /simulat/i);
  assert.throws(() => validateRun({ ...candidate, workloads: [sample, sample] }, baseline), /request id/i);
  assert.throws(() => validateRun({
    ...candidate, workloads: [{ ...sample, parameters: { eligible: 20_000, limit: 100 } }]
  }, baseline), /workload/i);
  assert.throws(() => validateRun({
    ...candidate, workloads: [{ ...sample, concurrency: 4 }]
  }, baseline), /workload/i);
});

test('rejects sample provenance that contradicts its run', () => {
  const sample = candidate.workloads[0];
  for (const [field, value, error] of [
    ['environment', 'local', /environment/i], ['release', 'baseline', /release/i],
    ['fixtureDigest', 'd'.repeat(64), /fixture digest/i], ['simulated', true, /simulat/i]
  ]) {
    assert.throws(() => validateRun({
      ...candidate, workloads: [{ ...sample, [field]: value }]
    }, baseline), error);
  }
});
