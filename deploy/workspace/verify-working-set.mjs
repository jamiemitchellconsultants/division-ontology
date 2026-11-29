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
  if (!/^[A-Za-z0-9._~+/-]+=*$/.test(token)) {
    throw new Error('Workspace reader access token has an invalid format.');
  }

  const release = await readRelease();
  if (release !== expectedRelease) throw new Error('Observed workspace release differs from the expected release.');

  async function request(url, headers = {}) {
    try {
      return await fetchImpl(url, {
        headers,
        credentials: 'omit',
        redirect: 'error',
        signal: AbortSignal.timeout(30_000)
      });
    } catch {
      throw new Error(`Workspace request failed for ${url.pathname}.`);
    }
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

const digestFields = {
  fixtureDigest: 'fixture',
  profileDigest: 'profile',
  vectorDigest: 'vector'
};
const hasText = value => typeof value === 'string' && value.trim().length > 0;

function checkSampleProvenance(run, sample) {
  const expected = {
    release: run.release,
    environment: run.environment,
    fixtureDigest: sample.parameters?.fixtureDigest ?? run.fixtureDigest,
    profileDigest: run.profileDigest,
    vectorDigest: run.vectorDigest,
    simulated: run.simulated ?? false
  };
  for (const [key, value] of Object.entries(expected)) {
    if (Object.hasOwn(sample, key) && sample[key] !== value) {
      const label = digestFields[key] ? `${digestFields[key]} digest` : key;
      throw new Error(`Workload sample ${label} differs from the run.`);
    }
  }
}

function workloadKey(sample) {
  const parameters = sample.parameters ?? {};
  if (typeof parameters !== 'object' || Array.isArray(parameters)) {
    throw new Error('Workload parameters must be an object.');
  }
  const entries = Object.entries(parameters);
  if (entries.some(([, value]) =>
    typeof value !== 'string' && typeof value !== 'boolean' && !Number.isFinite(value))) {
    throw new Error('Workload parameters must be strings, booleans or finite numbers.');
  }
  entries.sort(([left], [right]) => left < right ? -1 : left > right ? 1 : 0);
  return JSON.stringify([sample.case, sample.concurrency, entries]);
}

function summarizeWorkloads(run) {
  if (!hasText(run?.release)) throw new Error('Supply a release identifier.');
  if (!['aws', 'home-lab', 'local'].includes(run.environment)) throw new Error('Unknown run environment.');
  if (!['baseline', 'candidate'].includes(run.phase)) throw new Error('Unknown run phase.');
  if (run.environment === 'aws' && run.simulated) throw new Error('Simulated evidence cannot qualify AWS.');

  for (const [key, label] of Object.entries(digestFields)) {
    if (typeof run[key] !== 'string' || !/^[a-f0-9]{64}$/.test(run[key])) {
      throw new Error(`Supply a SHA-256 ${label} digest.`);
    }
  }

  if (!Array.isArray(run.workloads) || !run.workloads.length) throw new Error('Supply workload outcomes.');
  const ids = new Set();
  const counts = new Map();
  let hasSemantic = false;
  for (const sample of run.workloads) {
    if (!hasText(sample?.requestId) || ids.has(sample.requestId)) {
      throw new Error('Each workload sample needs a unique request ID.');
    }
    ids.add(sample.requestId);
    if (!hasText(sample.case) || !Number.isSafeInteger(sample.concurrency) || sample.concurrency < 1) {
      throw new Error('Each workload sample needs a case and positive concurrency.');
    }
    const { status, elapsedMs } = sample;
    if (status !== null && (!Number.isInteger(status) || status < 100 || status > 599)) {
      throw new Error('Workload status must be an HTTP status or null for no response.');
    }
    if (run.phase === 'candidate' && (status === null || status < 200 || status >= 300)) {
      throw new Error('Candidate workload status must indicate success.');
    }
    if (!Number.isFinite(elapsedMs) || elapsedMs < 0) {
      throw new Error('Workload elapsed time must be a non-negative number.');
    }
    checkSampleProvenance(run, sample);
    hasSemantic ||= sample.case.startsWith('semantic-');
    const key = workloadKey(sample);
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  if (run.phase === 'baseline' && hasSemantic &&
      (!Number.isSafeInteger(run.dbBudgetBytes) || run.dbBudgetBytes <= 0)) {
    throw new Error('Publish the baseline database memory budget in bytes.');
  }
  return counts;
}

export function validateRun(record, baseline) {
  const workloadCounts = summarizeWorkloads(record);
  if (record.phase === 'candidate' && baseline === undefined) {
    throw new Error('A candidate needs its pinned baseline record.');
  }
  if (baseline === undefined) return;

  const baselineCounts = summarizeWorkloads(baseline);
  if (baseline.phase !== 'baseline' || record.phase !== 'candidate') {
    throw new Error('Compare a candidate run to a baseline run.');
  }
  if (record.environment !== baseline.environment || Boolean(record.simulated) !== Boolean(baseline.simulated)) {
    throw new Error('Candidate environment differs from the baseline environment.');
  }
  for (const [key, label] of Object.entries(digestFields)) {
    if (record[key] !== baseline[key]) throw new Error(`Candidate ${label} digest differs from the baseline.`);
  }
  if (workloadCounts.size !== baselineCounts.size ||
      [...baselineCounts].some(([key, count]) => workloadCounts.get(key) !== count)) {
    throw new Error('Candidate workload cases, parameters or sample counts differ from the baseline.');
  }
}

const semanticSizes = [10_000, 20_000];
const semanticConcurrency = [1, 4];

function semanticGroupKey(eligible, concurrency) {
  if (!semanticSizes.includes(eligible) || !semanticConcurrency.includes(concurrency)) {
    throw new Error('Unknown semantic workload group.');
  }
  return `${eligible} vectors at concurrency ${concurrency}`;
}

function summarizeSemanticGroups(run) {
  if (!Array.isArray(run.groups) || run.groups.length !== semanticSizes.length * semanticConcurrency.length) {
    throw new Error('Supply four semantic workload groups.');
  }

  // For semantic workloads, elapsedMs is the client-measured statement duration.
  const timingsByGroup = new Map();
  for (const sample of run.workloads) {
    if (!sample.case.startsWith('semantic-')) continue;
    const key = semanticGroupKey(sample.parameters?.eligible, sample.concurrency);
    if (sample.status === null || sample.status < 200 || sample.status >= 300) {
      throw new Error(`Semantic sample needs a successful measurement for ${key}.`);
    }
    if (!timingsByGroup.has(key)) timingsByGroup.set(key, []);
    timingsByGroup.get(key).push(sample.elapsedMs);
  }

  const groups = new Map();
  for (const group of run.groups) {
    const key = semanticGroupKey(group?.eligible, group?.concurrency);
    if (groups.has(key)) throw new Error(`Duplicate semantic workload group for ${key}.`);
    const timings = timingsByGroup.get(key) ?? [];
    if (timings.length < 100 || group.count !== timings.length) {
      throw new Error(`Semantic sample count must match at least 100 measurements for ${key}.`);
    }
    const p95Ms = timings.sort((left, right) => left - right)[Math.ceil(timings.length * 0.95) - 1];
    if (group.p95Ms !== p95Ms) throw new Error(`Semantic p95 differs from its measured samples for ${key}.`);
    if (!Number.isSafeInteger(group.peakAboveIdleBytes) || group.peakAboveIdleBytes < 0) {
      throw new Error(`Supply a measured database peak above idle in bytes for ${key}.`);
    }
    if (!Number.isSafeInteger(group.tempBytes) || group.tempBytes < 0) {
      throw new Error(`Supply measured temporary bytes for ${key}.`);
    }
    if (typeof group.parityDigest !== 'string' || !/^[a-f0-9]{64}$/.test(group.parityDigest)) {
      throw new Error(`Supply a SHA-256 semantic parity digest for ${key}.`);
    }
    groups.set(key, group);
  }
  return groups;
}

export function compareSemanticRuns(baseline, candidate) {
  validateRun(candidate, baseline);
  if (candidate.release.trim() === baseline.release.trim()) {
    throw new Error('Baseline and candidate must have distinct releases.');
  }
  const baselineIds = new Set(baseline.workloads.map(({ requestId }) => requestId));
  if (candidate.workloads.some(({ requestId }) => baselineIds.has(requestId))) {
    throw new Error('Baseline and candidate samples must have distinct request IDs.');
  }
  const originalGroups = summarizeSemanticGroups(baseline);
  const candidateGroups = summarizeSemanticGroups(candidate);
  const { dbBudgetBytes: budget, dbHeadroomBytes: headroom } = baseline;
  if (budget > Math.max(...[...originalGroups.values()].map(group => group.peakAboveIdleBytes))) {
    throw new Error('The published database budget exceeds the measured baseline peak above idle.');
  }
  if (!Number.isSafeInteger(headroom) || headroom <= 0) {
    throw new Error('Supply measured database headroom in the baseline record as dbHeadroomBytes.');
  }
  if (budget > headroom) throw new Error('The published database budget exceeds the measured database headroom.');
  for (const [key, group] of candidateGroups) {
    const original = originalGroups.get(key);
    if (group.parityDigest !== original.parityDigest) throw new Error(`Semantic parity differs for ${key}.`);
    if (group.peakAboveIdleBytes > budget) throw new Error(`Database memory exceeds the baseline budget for ${key}.`);
    if (group.tempBytes > original.tempBytes) throw new Error(`Temporary bytes exceed the baseline for ${key}.`);
    if (group.p95Ms > original.p95Ms) throw new Error(`Semantic p95 exceeds the baseline for ${key}.`);
  }
}

async function readEvidenceJson(path, label) {
  const contents = await readFile(path, 'utf8');
  try {
    return JSON.parse(contents);
  } catch {
    throw new Error(`${label} must be JSON.`);
  }
}

async function readDeploymentRelease(path) {
  if (!path) throw new Error('Supply WORKSPACE_VERIFY_RELEASE_FILE from the running deployment metadata.');
  const metadata = await readEvidenceJson(path, 'Deployment release metadata');
  if (!hasText(metadata?.release)) {
    throw new Error('Deployment release metadata must contain a release identifier.');
  }
  return metadata.release;
}

async function main(args, env) {
  if (args[0] === 'compare-semantic' && args.length === 3) {
    const baseline = await readEvidenceJson(args[1], 'Baseline record');
    const candidate = await readEvidenceJson(args[2], 'Candidate record');
    compareSemanticRuns(baseline, candidate);
    console.log(JSON.stringify({
      baseline: baseline.release,
      candidate: candidate.release,
      environment: candidate.environment,
      simulated: Boolean(candidate.simulated),
      groups: candidate.groups.length
    }));
    return;
  }
  if (args[0] === 'validate' && (args.length === 2 || args.length === 3)) {
    const record = await readEvidenceJson(args[1], 'Run record');
    const baseline = args[2] ? await readEvidenceJson(args[2], 'Baseline record') : undefined;
    validateRun(record, baseline);
    console.log(JSON.stringify({
      release: record.release,
      environment: record.environment,
      phase: record.phase,
      samples: record.workloads.length,
      comparedTo: baseline?.release
    }));
    return;
  }
  if (args.length !== 1 || args[0] !== 'smoke') {
    throw new Error('Use verify-working-set.mjs smoke, validate RUN.json [BASELINE.json], or compare-semantic BASELINE.json CANDIDATE.json.');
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
