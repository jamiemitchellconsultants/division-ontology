import { createHash } from 'node:crypto';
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

const contributionFamilies = ['small-details', 'wide-annotations', 'shared-traversal', 'oversized-record'];
const contributionEnvelopeLimit = 5 * 1024 ** 2;
const contributionPartBytes = 256 * 1024;
const isDigest = value => typeof value === 'string' && /^[a-f0-9]{64}$/.test(value);

function validateCollectionProgress(pages, count, firstRoute) {
  let cursor = null;
  let entries = 0;
  const issued = new Set();
  for (const [index, page] of pages.entries()) {
    const next = page.nextCursorDigest ?? null;
    const canDefer = index === 0 && firstRoute === 'traversal' && next !== null;
    if (page.route !== (index === 0 ? firstRoute : 'collection') ||
        (page.cursorDigest ?? null) !== cursor || (index > 0 && cursor === null) ||
        (next !== null && (!isDigest(next) || issued.has(next)))) {
      throw new Error('Contribution collection cursor did not advance in order.');
    }
    if (!Number.isSafeInteger(page.entries) || page.entries < (canDefer ? 0 : 1) || page.entries > 50) {
      throw new Error('Contribution collection returned an invalid entry count.');
    }
    if (next !== null) issued.add(next);
    cursor = next;
    entries += page.entries;
  }
  if (cursor !== null || entries !== count) throw new Error('Contribution collection did not recover its expected entry count.');
}

function validateRecordProgress(group) {
  const [reference, ...parts] = group.samples;
  if (!Number.isSafeInteger(group.standaloneEnvelopeBytes) || group.standaloneEnvelopeBytes <= contributionEnvelopeLimit ||
      !['detail', 'collection'].includes(reference?.route) || !isDigest(reference.openTokenDigest)) {
    throw new Error('Oversized record evidence must include its open reference and standalone envelope size.');
  }
  const total = parts[0]?.totalBytes;
  if (!Number.isSafeInteger(total) || total <= contributionPartBytes) throw new Error('Supply the oversized record byte length.');
  if (!isDigest(group.reconstructedDigest) || group.reconstructedDigest !== group.expectedRecordDigest) {
    throw new Error('Reconstructed record digest does not match the pinned record.');
  }
  let cursor = reference.openTokenDigest;
  let offset = 0;
  let ordinal = 0;
  let resumed = false;
  let previous;
  const issued = new Set([cursor]);
  for (const part of parts) {
    const next = part.nextCursorDigest ?? null;
    const expected = Math.min(contributionPartBytes, total - offset);
    if (part.route !== 'record' || part.totalBytes !== total) throw new Error('Record parts do not share one byte length.');
    if (part.recordDigest !== group.reconstructedDigest) throw new Error('Record parts do not match the reconstructed digest.');
    if (previous && part.ordinal === ordinal - 1) {
      if (part.ordinal === 0 || part.cursorDigest !== previous.cursorDigest ||
          next !== (previous.nextCursorDigest ?? null) || part.partBytes !== previous.partBytes ||
          part.parityDigest !== previous.parityDigest) throw new Error('Record resume changed the retried part.');
      resumed = true;
      continue;
    }
    if (cursor === null || part.cursorDigest !== cursor || part.ordinal !== ordinal || part.partBytes !== expected ||
        (next === null) !== (offset + expected === total) || (next && (!isDigest(next) || issued.has(next)))) {
      throw new Error('Record part cursor, ordinal or bytes are inconsistent.');
    }
    if (next !== null) issued.add(next);
    offset += expected;
    cursor = next;
    ordinal++;
    previous = part;
  }
  if (offset !== total || cursor !== null) throw new Error('Record parts did not recover the full byte length.');
  if (!resumed) throw new Error('Supply evidence of an interrupted and resumed record part.');
}

function validateContributionFamily(group) {
  const annotations = group.samples.filter(sample => sample.ownerKind === 'annotations');
  switch (group.family) {
    case 'small-details': {
      const codifications = group.samples.filter(sample => sample.ownerKind === 'codifications');
      for (const pages of [annotations, codifications]) {
        validateCollectionProgress(pages, 123, 'detail');
        if (pages.map(page => page.entries).join() !== '50,50,23') throw new Error('Small details must fill 50, 50 and 23 entries.');
      }
      break;
    }
    case 'wide-annotations':
      validateCollectionProgress(annotations, 123, 'detail');
      if (group.textBytes !== 128 * 1024 || annotations[0].entries >= 50) {
        throw new Error('Supply a size-limited page of 128 KiB annotations.');
      }
      break;
    case 'shared-traversal': {
      const [graph, ...continued] = group.samples;
      if (group.textBytes !== 70 * 1024 || graph.route !== 'traversal' || !Array.isArray(graph.owners) ||
          graph.owners.length !== 2 || new Set(graph.owners.map(owner => owner?.ownerDigest)).size !== 2 ||
          !graph.owners.some(owner => owner?.occurrences > 1) || !graph.owners.some(owner => owner?.entries === 0) ||
          !graph.owners.every(owner => isDigest(owner?.ownerDigest) && Number.isSafeInteger(owner.occurrences) && owner.occurrences > 0)) {
        throw new Error('Supply two distinct traversal owners, a repeated owner and a zero-entry prefix.');
      }
      for (const owner of graph.owners) {
        const pages = continued.filter(page => page.ownerDigest === owner.ownerDigest);
        validateCollectionProgress([{ ...owner, route: 'traversal' }, ...pages], 50, 'traversal');
      }
      break;
    }
    case 'oversized-record':
      validateRecordProgress(group);
      break;
  }
}

export function validateContributionRun(record) {
  if (record?.environment !== 'aws' || record.simulated || record.transport !== 'lambda') {
    throw new Error('Contribution qualification requires deployed Lambda evidence.');
  }
  if (!hasText(record.release) || !isDigest(record.fixtureDigest)) {
    throw new Error('Pin the deployed release and contribution fixture digest.');
  }
  if (!Array.isArray(record.cases) || record.cases.length !== contributionFamilies.length * 2) {
    throw new Error('Supply every contribution family at one and four concurrent requests.');
  }
  const groups = new Set();
  const requestIds = new Set();
  for (const group of record.cases) {
    const key = `${group?.family}/${group?.concurrency}`;
    if (!contributionFamilies.includes(group?.family) || ![1, 4].includes(group.concurrency) || groups.has(key)) {
      throw new Error('Contribution family or concurrency is unknown or duplicated.');
    }
    groups.add(key);
    if (!Array.isArray(group.samples) || !group.samples.length) throw new Error('A contribution family needs response samples.');
    for (const sample of group.samples) {
      if (!hasText(sample?.requestId) || requestIds.has(sample.requestId) ||
          sample.requestId !== sample.measurement?.requestId) throw new Error('A contribution sample needs a unique matched Lambda request ID.');
      requestIds.add(sample.requestId);
      if (sample.simulated || sample.measurement.simulated ||
          (sample.environment !== undefined && sample.environment !== 'aws') ||
          (sample.measurement.environment !== undefined && sample.measurement.environment !== 'aws')) {
        throw new Error('Every sample must come from the deployed Lambda environment.');
      }
      if (!['detail', 'collection', 'traversal', 'record'].includes(sample.route) ||
          sample.measurement.route !== sample.route) throw new Error('The Lambda measurement must match the contribution route.');
      if (!Number.isSafeInteger(sample.status) || sample.status < 200 || sample.status >= 300 ||
          sample.status !== sample.measurement.statusCode) throw new Error('Contribution samples require a measured successful response.');
      const bytes = sample.measurement.envelopeBytes;
      if (!Number.isSafeInteger(bytes) || bytes <= 0 || bytes > contributionEnvelopeLimit) {
        throw new Error('A measured Lambda contribution envelope must fit within 5 MiB.');
      }
      if (!isDigest(sample.parityDigest)) throw new Error('Supply a parity digest for every contribution sample.');
    }
    validateContributionFamily(group);
    const observedParity = createHash('sha256')
      .update(JSON.stringify(group.samples.map(({ route, parityDigest }) => [route, parityDigest]))).digest('hex');
    if (observedParity !== group.parityDigest || observedParity !== group.expectedParityDigest) {
      throw new Error('Contribution workload sample digests do not match pinned fixture parity.');
    }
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
  if (args[0] === 'qualify-contributions' && args.length === 2) {
    const record = await readEvidenceJson(args[1], 'Contribution record');
    validateContributionRun(record);
    console.log(JSON.stringify({ release: record.release, environment: record.environment, cases: record.cases.length }));
    return;
  }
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
    throw new Error('Use verify-working-set.mjs smoke, validate RUN.json [BASELINE.json], compare-semantic BASELINE.json CANDIDATE.json, or qualify-contributions RUN.json.');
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
