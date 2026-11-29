import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

function workspaceOrigin(value) {
  const url = new URL(value);
  if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) {
    throw new Error('Supply an HTTP or HTTPS workspace URL without credentials.');
  }
  return url;
}

export async function runSmoke({ baseUrl, healthBaseUrl = baseUrl, token, expectedRelease, readRelease, fetchImpl = fetch }) {
  if (!expectedRelease?.trim()) throw new Error('Supply the expected workspace release.');
  if (!token?.trim()) throw new Error('Supply a workspace reader access token.');

  const release = await readRelease();
  if (release !== expectedRelease) throw new Error('Observed workspace release differs from the expected release.');

  async function request(url, headers = {}) {
    return fetchImpl(url, {
      headers,
      credentials: 'omit',
      redirect: 'error',
      signal: AbortSignal.timeout(30_000)
    });
  }

  function assertStatus(response, label, expected) {
    if (response.status !== expected) {
      throw new Error(`${label} returned HTTP ${response.status}, expected ${expected}.`);
    }
    return response.status;
  }

  const session = new URL('/api/session', workspaceOrigin(baseUrl));
  const health = await request(new URL('/health', workspaceOrigin(healthBaseUrl)));
  const healthStatus = assertStatus(health, 'Workspace health', 200);
  const readiness = await health.json().catch(() => null);
  if (readiness?.status !== 'ready') throw new Error('Workspace health must return API readiness JSON.');

  const reader = await request(session, {
    authorization: `Bearer ${token}`
  });
  await reader.body?.cancel();
  const readerStatus = assertStatus(reader, 'Authenticated session', 200);
  const anonymous = await request(session);
  await anonymous.body?.cancel();
  const anonymousStatus = assertStatus(anonymous, 'Anonymous session', 401);
  return { release, healthStatus, readerStatus, anonymousStatus };
}

async function readDeploymentRelease(path) {
  if (!path) throw new Error('Supply WORKSPACE_VERIFY_RELEASE_FILE from the running deployment metadata.');
  const contents = await readFile(path, 'utf8');
  let metadata;
  try {
    metadata = JSON.parse(contents);
  } catch {
    throw new Error('Deployment release metadata must be JSON.');
  }
  if (typeof metadata?.release !== 'string' || !metadata.release.trim()) {
    throw new Error('Deployment release metadata must contain a release identifier.');
  }
  return metadata.release;
}

async function main(args, env) {
  if (args.length !== 1 || args[0] !== 'smoke') {
    throw new Error('Usage: node deploy/workspace/verify-working-set.mjs smoke');
  }
  const result = await runSmoke({
    baseUrl: env.WORKSPACE_VERIFY_ORIGIN,
    healthBaseUrl: env.WORKSPACE_VERIFY_HEALTH_ORIGIN,
    token: env.WORKSPACE_VERIFY_ACCESS_TOKEN,
    expectedRelease: env.WORKSPACE_VERIFY_APP_VERSION,
    readRelease: () => readDeploymentRelease(env.WORKSPACE_VERIFY_RELEASE_FILE)
  });
  console.log(JSON.stringify(result));
}

if (process.argv[1] && pathToFileURL(resolve(process.argv[1])).href === import.meta.url) {
  main(process.argv.slice(2), process.env).catch(error => {
    console.error(error.message);
    process.exitCode = 1;
  });
}
