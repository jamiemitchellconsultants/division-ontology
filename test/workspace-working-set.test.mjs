import assert from 'node:assert/strict';
import test from 'node:test';
import { runSmoke } from '../deploy/workspace/verify-working-set.mjs';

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
