import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { once } from 'node:events';
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { compareSemanticRuns, runSmoke, validateContributionRun, validateRun } from '../deploy/workspace/verify-working-set.mjs';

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

function semanticRun(phase) {
  const groups = [10_000, 20_000].flatMap(eligible => [1, 4].map(concurrency => ({
    eligible,
    concurrency,
    count: 100,
    peakAboveIdleBytes: 64 * 1024 ** 2,
    tempBytes: 4096,
    p95Ms: 25,
    parityDigest: 'a'.repeat(64)
  })));
  return {
    ...baseline,
    phase,
    release: phase,
    dbHeadroomBytes: 64 * 1024 ** 2,
    groups,
    workloads: groups.flatMap(({ eligible, concurrency, count, p95Ms }) =>
      Array.from({ length: count }, (_, index) => ({
        requestId: `${phase}-${eligible}-${concurrency}-${index}`,
        case: 'semantic-pinned-query',
        concurrency,
        parameters: { eligible, limit: 100 },
        status: 200,
        elapsedMs: index < 94 ? 5 : p95Ms
      })))
  };
}

test('compares all four exact-search workloads against baseline parity and limits', () => {
  const original = semanticRun('baseline');
  const next = semanticRun('candidate');
  assert.doesNotThrow(() => compareSemanticRuns(original, next));
  assert.doesNotThrow(() => compareSemanticRuns(original, { ...next, groups: [...next.groups].reverse() }));
  for (const [field, value, error] of [
    ['count', 99, /count/i],
    ['parityDigest', 'b'.repeat(64), /parity/i],
    ['peakAboveIdleBytes', original.dbBudgetBytes + 1, /budget/i],
    ['tempBytes', 4097, /temporary/i],
    ['p95Ms', 26, /p95/i]
  ]) {
    const groups = [{ ...next.groups[0], [field]: value }, ...next.groups.slice(1)];
    assert.throws(() => compareSemanticRuns(original, { ...next, groups }), error);
  }
});

test('uses each group’s measured p95 and rejects reused or missing samples', () => {
  const original = semanticRun('baseline');
  const next = semanticRun('candidate');
  const modified = change => ({ ...next, workloads: next.workloads.map(change) });
  const slow = modified((sample, index) => index >= 94 && index < 100
    ? { ...sample, elapsedMs: 26 } : sample);
  assert.throws(() => compareSemanticRuns(original, slow), /p95/i);
  assert.throws(() => compareSemanticRuns(original, {
    ...slow, groups: [{ ...next.groups[0], p95Ms: 26 }, ...next.groups.slice(1)]
  }), /p95/i);
  assert.throws(() => compareSemanticRuns(original, modified((sample, index) =>
    index === 0 ? { ...sample, requestId: original.workloads[0].requestId } : sample)), /request id/i);
  assert.throws(() => compareSemanticRuns(
    { ...original, workloads: original.workloads.slice(1) },
    { ...next, workloads: next.workloads.slice(1) }
  ), /count/i);
  assert.throws(() => compareSemanticRuns(original, {
    ...next, groups: [...next.groups.slice(1), next.groups[1]]
  }), /group/i);
  assert.throws(() => compareSemanticRuns({
    ...original, dbBudgetBytes: original.dbBudgetBytes + 1
  }, next), /budget/i);
});

test('requires the baseline budget to fit measured database headroom', () => {
  const original = semanticRun('baseline');
  const next = semanticRun('candidate');
  for (const dbHeadroomBytes of [undefined, original.dbBudgetBytes - 1]) {
    assert.throws(() => compareSemanticRuns({ ...original, dbHeadroomBytes }, next), /headroom/i);
  }
});

test('requires a distinct semantic candidate release', () => {
  const original = semanticRun('baseline');
  const next = { ...semanticRun('candidate'), release: original.release };
  assert.throws(() => compareSemanticRuns(original, next), /distinct.*release/i);
});

test('compares semantic run files and reports the recorded environment', async () => {
  const directory = await mkdtemp(join(tmpdir(), 'semantic-run-test-'));
  try {
    const baselineFile = join(directory, 'baseline.json');
    const candidateFile = join(directory, 'candidate.json');
    await Promise.all([
      writeFile(baselineFile, JSON.stringify({ ...semanticRun('baseline'), environment: 'local' })),
      writeFile(candidateFile, JSON.stringify({ ...semanticRun('candidate'), environment: 'local' }))
    ]);
    const { stdout } = await promisify(execFile)(process.execPath, [
      fileURLToPath(new URL('../deploy/workspace/verify-working-set.mjs', import.meta.url)),
      'compare-semantic', baselineFile, candidateFile
    ]);
    assert.deepEqual(JSON.parse(stdout), {
      baseline: 'baseline', candidate: 'candidate', environment: 'local', simulated: false, groups: 4
    });
  } finally {
    await rm(directory, { recursive: true, force: true });
  }
});

const maxEnvelope = 5 * 1024 ** 2;
const evidenceDigest = number => number.toString(16).padStart(64, '0');

function contributionQualification() {
  let sequence = 0;
  const sample = (route, fields = {}) => {
    const requestId = `lambda-${++sequence}`;
    return { route, requestId, status: 200, parityDigest: evidenceDigest(sequence),
      measurement: { requestId, route, statusCode: 200, envelopeBytes: maxEnvelope }, ...fields };
  };
  const collection = (ownerKind, ownerDigest, counts, initial = null) => {
    let cursorDigest = initial;
    return counts.map((entries, index) => {
      const nextCursorDigest = index + 1 < counts.length ? evidenceDigest(sequence + 10_000) : null;
      const response = sample(index || initial ? 'collection' : 'detail',
        { ownerKind, ownerDigest, entries, cursorDigest, nextCursorDigest });
      cursorDigest = nextCursorDigest;
      return response;
    });
  };
  const cases = [1, 4].flatMap(concurrency => {
    const firstOwner = evidenceDigest(1);
    const deferredOwner = evidenceDigest(2);
    const firstCursor = evidenceDigest(100);
    const deferredCursor = evidenceDigest(101);
    const openTokenDigest = evidenceDigest(200);
    const parts = [];
    const totalBytes = maxEnvelope + 1;
    const partSize = 256 * 1024;
    const recordDigest = evidenceDigest(400);
    let cursorDigest = openTokenDigest;
    for (let ordinal = 0; ordinal * partSize < totalBytes; ordinal++) {
      const partBytes = Math.min(partSize, totalBytes - ordinal * partSize);
      const nextCursorDigest = (ordinal + 1) * partSize < totalBytes ? evidenceDigest(ordinal + 201) : null;
      const part = { ordinal, partBytes, totalBytes, cursorDigest, nextCursorDigest, recordDigest,
        parityDigest: evidenceDigest(300 + ordinal) };
      parts.push(sample('record', part));
      if (ordinal === 1) parts.push(sample('record', part));
      cursorDigest = nextCursorDigest;
    }
    return [
      { family: 'small-details', samples: [
        ...collection('annotations', firstOwner, [50, 50, 23]),
        ...collection('codifications', deferredOwner, [50, 50, 23])
      ] },
      { family: 'wide-annotations', textBytes: 128 * 1024,
        samples: collection('annotations', firstOwner, [39, 39, 39, 6]) },
      { family: 'shared-traversal', textBytes: 70 * 1024, samples: [
        sample('traversal', { owners: [
          { ownerDigest: firstOwner, occurrences: 2, entries: 49, nextCursorDigest: firstCursor },
          { ownerDigest: deferredOwner, occurrences: 3, entries: 0, nextCursorDigest: deferredCursor }
        ] }),
        ...collection('annotations', firstOwner, [1], firstCursor),
        ...collection('annotations', deferredOwner, [50], deferredCursor)
      ] },
      { family: 'oversized-record', standaloneEnvelopeBytes: maxEnvelope + 100,
        reconstructedDigest: recordDigest, expectedRecordDigest: recordDigest,
        samples: [sample('detail', { openTokenDigest }), ...parts] }
    ].map(group => {
      const parityDigest = createHash('sha256')
        .update(JSON.stringify(group.samples.map(({ route, parityDigest }) => [route, parityDigest]))).digest('hex');
      return { ...group, concurrency, parityDigest, expectedParityDigest: parityDigest };
    });
  });
  return { environment: 'aws', transport: 'lambda', release: 'candidate', fixtureDigest: evidenceDigest(42), cases };
}

test('qualifies every contribution family with correlated Lambda envelopes at the boundary', () => {
  assert.doesNotThrow(() => validateContributionRun(contributionQualification()));
  for (const [change, error] of [
    [record => { record.cases.pop(); }, /family/i],
    [record => { record.environment = 'local'; }, /deployed Lambda/i],
    [record => { record.cases[0].samples[0].measurement.envelopeBytes++; }, /envelope/i],
    [record => { delete record.cases[0].samples[0].measurement.envelopeBytes; }, /envelope/i],
    [record => { record.cases[0].samples[0].measurement.requestId = 'wrong-invocation'; }, /request/i],
    [record => { record.cases[0].samples[0].measurement.route = 'record'; }, /route/i],
    [record => { record.cases[0].samples[0].measurement.simulated = true; }, /deployed Lambda/i],
    [record => {
      const page = record.cases[0].samples[1];
      page.nextCursorDigest = page.cursorDigest;
    }, /cursor/i],
    [record => { record.cases[3].samples.splice(3, 1); }, /resum/i],
    [record => { record.cases[3].samples.pop(); }, /record|bytes/i],
    [record => { record.cases[3].samples[4].parityDigest = evidenceDigest(800); }, /parity/i],
    [record => { record.cases[3].reconstructedDigest = evidenceDigest(900); }, /reconstructed.*digest/i]
  ]) {
    const record = contributionQualification();
    change(record);
    assert.throws(() => validateContributionRun(record), error);
  }
});
