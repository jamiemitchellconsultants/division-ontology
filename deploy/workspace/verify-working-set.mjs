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

const semanticLimits = [1, 100];

function canonical(value) {
  if (Array.isArray(value)) return value.map(canonical);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.keys(value).sort().map(key => [key, canonical(value[key])]));
  }
  return value;
}

// B9 compares hit identities, scores, order, text, provenance and index-pending status, so the digest
// is computed here from the observed responses rather than accepted from the run record.
export function semanticParityDigest(results, key, measured = new Map()) {
  if (!Array.isArray(results) || results.length === 0) throw new Error(`Supply observed semantic results for ${key}.`);
  const seen = new Set();
  const used = new Set();
  const byQuery = new Map();
  for (const result of results) {
    const { query, limit, response } = result ?? {};
    if (typeof query !== 'string' || !query || !semanticLimits.includes(limit)) {
      throw new Error(`Each semantic result needs a query and a limit of 1 or 100 for ${key}.`);
    }
    const id = `${limit}\u0000${query}`;
    if (seen.has(id)) throw new Error(`Duplicate semantic result for ${key}.`);
    seen.add(id);
    const sample = measured.get(result.requestId);
    if (!sample || used.has(result.requestId) || sample.parameters?.query !== query || sample.parameters?.limit !== limit) {
      throw new Error(`Each semantic result must come from a distinct measured request with the same query and limit for ${key}.`);
    }
    used.add(result.requestId);
    if (typeof response?.snapshotId !== 'string' || !Array.isArray(response.hits) ||
        typeof response.indexPending !== 'boolean' || response.hits.length > limit) {
      throw new Error(`Semantic result is not a complete search response within its limit for ${key}.`);
    }
    for (const hit of response.hits) {
      if (!hit?.entityKey || typeof hit.matchedText !== 'string' || !Number.isFinite(hit.score) || !hit.provenance) {
        throw new Error(`Semantic hit lacks its identity, score, text or provenance for ${key}.`);
      }
    }
    if (!byQuery.has(query)) byQuery.set(query, new Map());
    byQuery.get(query).set(limit, response);
  }
  for (const [query, limits] of byQuery) {
    if (limits.size !== semanticLimits.length) throw new Error(`Run every semantic query at limits 1 and 100 for ${key}.`);
    const [top, wide] = semanticLimits.map(limit => limits.get(limit));
    if (JSON.stringify(canonical(top.hits)) !== JSON.stringify(canonical(wide.hits.slice(0, 1))) ||
        top.snapshotId !== wide.snapshotId || top.indexPending !== wide.indexPending) {
      throw new Error(`The limit 1 result is not the top of the limit 100 result for "${query}" (${key}).`);
    }
  }
  const ordered = [...results].sort((a, b) => a.query < b.query ? -1 : a.query > b.query ? 1 : a.limit - b.limit)
    .map(({ query, limit, response }) => [query, limit, response.snapshotId, response.indexPending,
      response.hits.map(canonical)]);
  return createHash('sha256').update(JSON.stringify(ordered)).digest('hex');
}

function summarizeSemanticGroups(run) {
  if (!Array.isArray(run.groups) || run.groups.length !== semanticSizes.length * semanticConcurrency.length) {
    throw new Error('Supply four semantic workload groups.');
  }

  // For semantic workloads, elapsedMs is the client-measured statement duration.
  const timingsByGroup = new Map();
  const samplesByGroup = new Map();
  for (const sample of run.workloads) {
    if (!sample.case.startsWith('semantic-')) continue;
    const key = semanticGroupKey(sample.parameters?.eligible, sample.concurrency);
    if (sample.status === null || sample.status < 200 || sample.status >= 300) {
      throw new Error(`Semantic sample needs a successful measurement for ${key}.`);
    }
    if (!timingsByGroup.has(key)) {
      timingsByGroup.set(key, []);
      samplesByGroup.set(key, new Map());
    }
    timingsByGroup.get(key).push(sample.elapsedMs);
    samplesByGroup.get(key).set(sample.requestId, sample);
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
    const parityDigest = semanticParityDigest(group.results, key, samplesByGroup.get(key));
    if (group.parityDigest !== undefined && group.parityDigest !== parityDigest) {
      throw new Error(`The recorded semantic parity digest does not match the observed results for ${key}.`);
    }
    groups.set(key, { ...group, parityDigest });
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

const impactMiB = 1024 ** 2;
const impactMemoryLimit = 800 * impactMiB;

export const impactQualificationCases = Object.freeze([
  ...['reference', 'doubled'].flatMap(fixture => [
    ['cold-search', 'lead-first'], ['warm-search', 'lead-first'], ['later-page', 'lead-next'],
    ['depth-four', 'trace-depth-four'], ['depth-six', 'trace-depth-six'], ['cited-preview', 'preview-cited'],
    ['maximum-preview', 'preview-maximum']
  ].map(([name, workload]) => ({
    name: `${fixture}/${name}`, fixture, workload,
    minimum: fixture === 'reference' && ['warm-search', 'later-page', 'depth-four'].includes(name) ? 100 : 1
  }))),
  ...[100, 1_000, 10_000].map(edges => ({
    name: `fanout/${edges}`, fixture: `fanout-${edges}`, workload: 'trace-depth-six', minimum: 1, edges
  })),
  ...[1, 8, 32].map(total => ({
    name: `evidence/${total}`, fixture: `evidence-${total}`, workload: 'preview-cited', minimum: 1,
    evidenceBytes: total * impactMiB
  })),
  { name: 'turnover/before', fixture: 'doubled', workload: 'lead-first', minimum: 1 },
  { name: 'turnover/after', fixture: 'replacement', workload: 'lead-first', minimum: 1 }
]);

export function validateImpactRun(record, baseline) {
  const aws = record?.environment === 'aws';
  if (!['aws', 'local', 'home-lab'].includes(record?.environment) ||
      (aws && (record.simulated !== false || record.transport !== 'lambda'))) {
    throw new Error('AWS impact qualification requires deployed Lambda evidence.');
  }
  const { deployment, relatedRuns } = record;
  if (!hasText(record.id) || !hasText(record.release) || !hasText(deployment?.id) ||
      deployment.release !== record.release || !Number.isSafeInteger(deployment.gatewayTimeoutMs) ||
      deployment.gatewayTimeoutMs < 1) throw new Error('Pin the impact release, named deployment and request timeout.');
  const runs = [record.id, relatedRuns?.semantic, relatedRuns?.contributions];
  if (!runs.every(hasText) || new Set(runs).size !== 3)
    throw new Error('Reference the independent database and contribution run IDs.');

  if (!Array.isArray(baseline) || !Array.isArray(record.fixtures) || !Array.isArray(record.cases))
    throw new Error('Supply pinned impact fixtures and the complete workload matrix.');
  const fixtureById = new Map();
  const fixtureDigests = new Set();
  for (const fixture of record.fixtures) {
    if (!hasText(fixture?.id) || !isDigest(fixture.digest) || fixtureById.has(fixture.id) || fixtureDigests.has(fixture.digest))
      throw new Error('Each fixture needs a distinct identity and snapshot digest.');
    fixtureById.set(fixture.id, fixture);
    fixtureDigests.add(fixture.digest);
  }

  const pins = new Map();
  for (const fixtureId of ['reference', 'doubled']) {
    const fixture = fixtureById.get(fixtureId);
    const original = baseline.find(item => item?.fixtureDigest === fixture?.digest);
    const names = ['lead-first', 'lead-next', 'trace-depth-four', 'preview-cited'];
    if (!Array.isArray(original?.workloads) || original.nodes !== fixture?.nodes || original.assertions !== fixture?.assertions ||
        names.some(name => original.workloads.filter(item =>
          (item.name ?? item.case) === name && item.status === 200 && isDigest(item.resultDigest)).length !== 1)) {
      throw new Error(`Pin the ${fixtureId} fixture to its I1 workload digests.`);
    }
    pins.set(fixtureId, new Map(original.workloads.map(workload => [workload.name ?? workload.case, workload.resultDigest])));
  }

  const specs = new Map(impactQualificationCases.map(spec => [spec.name, spec]));
  const requests = new Set(), invocations = new Set(), groups = new Set();
  const summaries = [];
  const observations = [];
  let peakBytes = 0;
  if (record.cases.length !== specs.size * 2) throw new Error('Supply the full impact workload matrix at one and four concurrent requests.');
  for (const group of record.cases) {
    const spec = specs.get(group?.name);
    const groupKey = `${group?.name}/${group?.concurrency}`;
    if (!spec || ![1, 4].includes(group.concurrency) || groups.has(groupKey) ||
        group.fixture !== spec.fixture || group.workload !== spec.workload) throw new Error(`Invalid impact workload matrix case ${groupKey}.`);
    groups.add(groupKey);

    const fixture = fixtureById.get(spec.fixture);
    const size = spec.fixture === 'reference' ? 1 : 2;
    if (fixture?.nodes !== size * 10_000 || fixture.assertions !== size * 50_000 ||
        (spec.edges !== undefined && fixture.eligibleEdges !== spec.edges) ||
        (spec.evidenceBytes !== undefined && (fixture.evidenceBytes !== spec.evidenceBytes ||
          !positiveInteger(fixture.citedBytes) || !positiveInteger(fixture.uncitedBytes) ||
          fixture.citedBytes + fixture.uncitedBytes !== spec.evidenceBytes))) {
      throw new Error(`Wrong fixture cardinality, fan-out or evidence for ${groupKey}.`);
    }
    if (!Array.isArray(group.samples) || group.samples.length < Math.max(spec.minimum, group.concurrency))
      throw new Error(`Missing response samples in the impact matrix for ${groupKey}.`);
    if (spec.workload === 'preview-maximum' &&
        (group.parameters?.traceCount !== 5 || group.parameters?.startsPerTrace !== 20 ||
         group.parameters?.maxDepth !== 6 || !positiveInteger(group.parameters?.citedPaths))) {
      throw new Error(`The maximum preview must cite a path from five traces of twenty starts at depth six in ${groupKey}.`);
    }
    const elapsed = [];
    const intervals = [];
    let groupPeak = 0;
    for (const sample of group.samples) {
      if (!hasText(sample?.requestId) || !hasText(sample.invocationId) ||
          requests.has(sample.requestId) || invocations.has(sample.invocationId))
        throw new Error(`A request and invocation must be unique in ${groupKey}.`);
      requests.add(sample.requestId);
      invocations.add(sample.invocationId);
      if (sample.environment !== record.environment || sample.release !== record.release ||
          sample.deployment !== deployment.id || (aws && sample.simulated)) {
        throw new Error(`Sample provenance differs from the deployment in ${groupKey}.`);
      }
      if (sample.fixtureDigest !== fixture.digest || sample.snapshotId !== fixture.digest)
        throw new Error(`Snapshot and fixture digest differ in ${groupKey}.`);
      if (sample.status !== 200 || sample.failed || !Number.isFinite(sample.elapsedMs) || sample.elapsedMs < 0)
        throw new Error(`Every request in ${groupKey} must complete with a successful response.`);
      const expected = pins.get(spec.fixture)?.get(spec.workload);
      if (!isDigest(sample.resultDigest) || (expected && sample.resultDigest !== expected))
        throw new Error(`Result differs from pinned parity in ${groupKey}.`);
      const memory = sample.memory;
      if (memory?.invocationId !== sample.invocationId || !hasText(memory.instanceId) ||
          (aws && (memory.source !== 'lambda-report' || memory.simulated)) || !positiveInteger(memory.peakBytes)) {
        throw new Error(`Missing memory report for the matched invocation in ${groupKey}.`);
      }
      if (memory.peakBytes > impactMemoryLimit) throw new Error(`API peak memory exceeds 800 MiB in ${groupKey}.`);
      if (!positiveInteger(sample.responseBytes) || !withinBytes(sample.cacheBytes, 64 * impactMiB) ||
          !withinBytes(sample.spillBytes, 128 * impactMiB)) throw new Error(`Invalid response, cache or spill measurement in ${groupKey}.`);
      if (spec.workload.startsWith('preview-') && sample.elapsedMs > Math.min(30_000, deployment.gatewayTimeoutMs))
        throw new Error(`Assessment preview exceeds the deployment timeout in ${groupKey}.`);
      if (!positiveInteger(sample.startedAtMs) || !positiveInteger(sample.finishedAtMs) || sample.finishedAtMs <= sample.startedAtMs)
        throw new Error(`Record the observed start and finish of each invocation in ${groupKey}.`);
      if (spec.name.endsWith('/cold-search') &&
          (!Number.isFinite(memory.initDurationMs) || memory.initDurationMs <= 0))
        throw new Error(`Cold search requires a measured initialization in ${groupKey}.`);
      const observation = { sample, spec, instance: memory.instanceId };
      observations.push(observation);
      intervals.push([sample.startedAtMs, 1], [sample.finishedAtMs, -1]);
      elapsed.push(sample.elapsedMs);
      groupPeak = Math.max(groupPeak, memory.peakBytes);
    }
    let parallel = 0, observedConcurrency = 0;
    intervals.sort(([timeA, deltaA], [timeB, deltaB]) => timeA - timeB || deltaA - deltaB);
    for (const [, delta] of intervals) {
      parallel += delta;
      observedConcurrency = Math.max(observedConcurrency, parallel);
    }
    if (observedConcurrency !== group.concurrency)
      throw new Error(`Observed concurrency did not match ${groupKey}.`);
    elapsed.sort((a, b) => a - b);
    const p95Ms = elapsed[Math.ceil(elapsed.length * 0.95) - 1];
    const isSearch = spec.workload.startsWith('lead-');
    if (spec.fixture === 'reference' && spec.minimum >= 100 &&
        p95Ms > (isSearch ? 2_000 : 5_000)) throw new Error(`Impact p95 exceeds the reference limit in ${groupKey}.`);
    peakBytes = Math.max(peakBytes, groupPeak);
    summaries.push({ name: group.name, concurrency: group.concurrency, fixtureDigest: fixture.digest,
      samples: elapsed.length, p95Ms, maxMs: elapsed.at(-1), peakBytes: groupPeak });
  }
  const earliestFinishByInstance = new Map();
  for (const { sample, instance } of observations) {
    const key = `${sample.snapshotId}/${instance}`;
    earliestFinishByInstance.set(key, Math.min(earliestFinishByInstance.get(key) ?? Infinity, sample.finishedAtMs));
  }
  for (const { sample, spec, instance } of observations) {
    if (spec.name.endsWith('/warm-search') &&
        (sample.memory.initDurationMs || earliestFinishByInstance.get(`${sample.snapshotId}/${instance}`) > sample.startedAtMs))
      throw new Error(`Warm search requires a completed request on the same instance and snapshot for ${spec.name}.`);
  }
  const turnover = record.turnover;
  if (!hasText(turnover?.activationId) || !positiveInteger(turnover.activatedAtMs) ||
      turnover.deployment !== deployment.id || turnover.environment !== record.environment || turnover.release !== record.release ||
      turnover.beforeSnapshot !== fixtureById.get('doubled')?.digest ||
      turnover.afterSnapshot !== fixtureById.get('replacement')?.digest ||
      observations.some(({ sample, spec }) =>
        (spec.name === 'turnover/before' && sample.finishedAtMs > turnover.activatedAtMs) ||
        (spec.name === 'turnover/after' && sample.startedAtMs < turnover.activatedAtMs))) {
    throw new Error('Turnover samples must bracket an observed activation between the two pinned snapshots.');
  }
  return { environment: record.environment, release: record.release, deployment: deployment.id,
    peakBytes, cases: summaries };

  function positiveInteger(value) {
    return Number.isSafeInteger(value) && value > 0;
  }

  function withinBytes(value, limit) {
    return Number.isSafeInteger(value) && value >= 0 && value <= limit;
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
  if (args[0] === 'qualify-impact' && args.length === 3) {
    const record = await readEvidenceJson(args[1], 'Impact qualification record');
    const baseline = await readEvidenceJson(args[2], 'Impact parity baseline');
    console.log(JSON.stringify(validateImpactRun(record, baseline)));
    return;
  }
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
    throw new Error('Use verify-working-set.mjs smoke, validate RUN.json [BASELINE.json], compare-semantic BASELINE.json CANDIDATE.json, qualify-contributions RUN.json, or qualify-impact RUN.json BASELINE.json.');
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
