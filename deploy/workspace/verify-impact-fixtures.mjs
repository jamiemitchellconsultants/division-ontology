// Additional deployed acceptance for #198. The workspace must be assigned to the synthetic Order Fulfilment fixture.
import assert from 'node:assert/strict';
import { execFile, execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { performance } from 'node:perf_hooks';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { chromium } from 'playwright';
import { pinnedBytes } from '../../src/workspace/bundle.mjs';
import { prepareImpactFixtures } from './impact-fixture-bundles.mjs';
import { describeFixture } from './verify-replay.mjs';

const [evidence, original, referenceDirectory, ...compose] = process.argv.slice(2);
assert.ok(evidence && referenceDirectory && compose[0] === 'compose',
  'Supply an evidence directory, original snapshot, reference bundle and Docker Compose arguments.');
assert.match(original, /^[a-f0-9]{64}$/);
const origin = process.env.WORKSPACE_VERIFY_ORIGIN;
assert.ok(origin, 'Supply the synthetic workspace origin.');
const loopbackHosts = (process.env.WORKSPACE_VERIFY_LOOPBACK_HOSTS || '').split(',').filter(Boolean);
assert.ok(loopbackHosts.every(host => /^[a-z0-9.-]+$/i.test(host)), 'Expected valid hostnames.');
const browserArgs = loopbackHosts.length
  ? ['--host-resolver-rules=' + loopbackHosts.map(host => 'MAP ' + host + ' 127.0.0.1').join(','), '--no-proxy-server']
  : [];
const exec = promisify(execFile);
const operator = async (service, args, options = []) => {
  const { stdout } = await exec('docker', [...compose, 'run', '--rm', '--no-deps', '-T', ...options, service, ...args],
    { timeout: 120_000, windowsHide: true });
  return stdout;
};
const replay = (...args) => operator('replay', args);
const record = (check, details) => console.log(JSON.stringify({ check, status: 'pass', ...details }));
const checkout = fileURLToPath(new URL('../../', import.meta.url));
const revision = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: checkout, encoding: 'utf8' }).trim();
const corpus = join(checkout, 'test/impact-corpus');
// Read the committed baseline bytes so checkout line endings do not affect comparisons.
const expected = (fixture, step, file) =>
  pinnedBytes(checkout, revision, `test/impact-corpus/${fixture}/expected/${step}/${file}`).toString('utf8');
const key = (source, node) => ({ sourceId: 'fixture/' + source, nodeIri: 'https://example.test/' + source + '/graph#' + node });
const hasGap = (result, code) => result.gaps.some(gap => gap.code === code);
const ids = result => result.paths.map(path => path.id);
const knownOrder = { sourceId: 'fixture/ecommerce', kind: 'concept', identifier: 'https://example.test/ecommerce/ontology#Order' };

async function login(browser, role) {
  const page = await browser.newPage();
  const prefix = 'WORKSPACE_VERIFY_' + role.toUpperCase();
  const username = process.env[prefix + '_USERNAME'];
  const password = process.env[prefix + '_PASSWORD'];
  assert.ok(username && password, 'Supply the fixture ' + role + ' credentials.');
  await page.goto(origin);
  await page.getByRole('button', { name: 'Sign in to the workspace' }).click();
  await page.locator('#username').fill(username);
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();
  await page.getByRole('heading', { name: 'Published inventory' }).waitFor({ timeout: 20_000 });
  await page.getByText(original, { exact: true }).waitFor();
  const session = page.waitForRequest(request => new URL(request.url()).pathname === '/api/session');
  await page.goto(origin + '/entity/' + Buffer.from(JSON.stringify(knownOrder)).toString('base64url'));
  const { authorization } = await (await session).allHeaders();
  assert.match(authorization ?? '', /^Bearer [^ ]+$/, 'The ' + role + ' session must be authenticated.');

  async function call(path, body, { status = 200, method = body === undefined ? 'GET' : 'POST', anonymous = false } = {}) {
    const response = await page.evaluate(async ({ path, body, method, authorization }) => {
      const headers = { 'content-type': 'application/json' };
      if (authorization) headers.authorization = authorization;
      const response = await fetch(path, {
        method, headers, credentials: authorization ? 'same-origin' : 'omit',
        signal: AbortSignal.timeout(30_000),
        body: body === undefined ? undefined : JSON.stringify(body)
      });
      return { status: response.status, text: await response.text() };
    }, { path, body, method, authorization: anonymous ? null : authorization });
    assert.equal(response.status, status,
      method + ' ' + path + ' expected ' + status + ', received ' + response.status + ' ' + response.text.slice(0, 350));
    return response.text;
  }
  return { page, call, json: async (...args) => JSON.parse(await call(...args)) };
}

async function activate(snapshot) {
  for (let attempt = 1; ; attempt++) {
    try {
      await operator('publisher', ['activate', snapshot]);
      break;
    } catch (error) {
      if (attempt === 40 || !/^snapshotIndexPending:/m.test(error.stderr ?? '')) throw error;
      await delay(3000);
    }
  }
  await describeFixture(replay, snapshot);
}

await describeFixture(replay, original);
const fixtures = await prepareImpactFixtures(join(evidence, 'fixtures'), referenceDirectory);
for (const fixture of Object.values(fixtures)) {
  assert.ok(fixture.manifest.sources.length && fixture.manifest.sources.every(source => source.id.startsWith('fixture/')),
    'Refusing to stage a non-synthetic bundle.');
  await operator('publisher', ['upload', '/bundle'], ['-v', fixture.directory + ':/bundle:ro']);
  await operator('publisher', ['stage', fixture.id]);
}
await describeFixture(replay, original);
writeFileSync(join(evidence, 'impact-fixtures.json'),
  JSON.stringify(Object.fromEntries(Object.entries(fixtures).map(([name, { id }]) => [name, id])), null, 2) + '\n');

const browser = await chromium.launch({ args: browserArgs, executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE });
let failure;
try {
  const reader = await login(browser, 'reader');
  const manager = await login(browser, 'manager');
  const search = (snapshotId, query, cursor) => reader.json('/api/impact/search', { snapshotId, query, cursor });
  const trace = (snapshotId, starts, maxDepth) => reader.json('/api/impact/paths', { snapshotId, starts, maxDepth });
  const comparePaths = (actual, fixture, step) => {
    const baseline = JSON.parse(expected(fixture, step, 'paths.json'));
    assert.deepEqual(ids(actual), ids(baseline), fixture + ' path IDs and order');
    const omitNulls = gap => Object.fromEntries(Object.entries(gap).filter(([, value]) => value !== null));
    assert.deepEqual(actual.gaps.map(omitNulls), baseline.gaps, fixture + ' gaps and counts');
    assert.deepEqual(actual.notFollowed, baseline.notFollowed ?? [], fixture + ' non-impact relationship counts');
  };

  const confluence = fixtures.confluence.id;
  await activate(confluence);
  const expense = key('policies', 'expense-policy');
  const orphan = key('policies', 'orphan');
  const leads = await search(confluence, 'expense');
  const supported = leads.leads.find(lead => lead.key.nodeIri === expense.nodeIri);
  assert.ok(supported?.supported && supported.reason.includes('selected-document'), 'expense is supported by page evidence');
  assert.match(supported.sourceCommit, /^[a-f0-9]{40}$/);
  const unsupported = leads.leads.find(lead => lead.key.nodeIri === orphan.nodeIri);
  assert.equal(unsupported?.supported, false);
  assert.equal(unsupported.reason, 'No verified evidence or supported mapping');
  const paths = await trace(confluence, [expense]);
  comparePaths(paths, 'confluence', '002');
  comparePaths(await trace(confluence, [orphan]), 'confluence', '003');
  const evidenceRows = paths.paths.flatMap(path => path.steps.flatMap(step => step.evidence ?? []));
  const page = evidenceRows.find(row => row.path === 'pages/expense-policy.md');
  assert.equal(page.page.title, 'Expense policy');
  assert.match(page.page.confluenceUrl, /\/pages\/1001$/);
  assert.ok(page.lines.length > 0);
  assert.ok(hasGap(paths, 'page-metadata-missing'));
  const legacy = await trace(confluence, [key('policies', 'ledger')], 1);
  const ordinary = legacy.paths.flatMap(path => path.steps.flatMap(step => step.evidence ?? []))
    .find(row => row.path === 'pages/legacy-notes.md');
  assert.equal(ordinary.role, 'selected-document');
  assert.ok(ordinary.lines.length > 0 && ordinary.page == null && !hasGap(legacy, 'page-metadata-missing'));
  const view = await reader.json('/api/impact/views', { snapshotId: confluence, focus: expense, level: 'context' });
  assert.ok(hasGap(view.view, 'no-c4-mapping'));

  const draftRecord = JSON.parse(readFileSync(join(corpus, 'confluence/inputs/007/assessment-input.json'), 'utf8'));
  const baseline = { snapshotId: confluence, record: draftRecord };
  const preview = await reader.json('/api/assessments/preview', baseline);
  assert.equal(preview.markdown, expected('confluence', '007', 'assessment.md'), 'workspace and CLI Markdown bytes');
  assert.equal(await reader.call('/api/assessments/preview', baseline),
    await reader.call('/api/assessments/preview', baseline), 'repeat preview bytes');
  assert.equal(await reader.call('/api/impact/search', { snapshotId: confluence, query: 'expense' }),
    await reader.call('/api/impact/search', { snapshotId: confluence, query: 'expense' }), 'repeat search bytes');
  const expenseRequest = { snapshotId: confluence, starts: [expense] };
  assert.equal(await reader.call('/api/impact/paths', expenseRequest),
    await reader.call('/api/impact/paths', expenseRequest), 'repeat path bytes');

  const publicSpec = await reader.call('/api/openapi/v1.json', undefined, { anonymous: true });
  const catalog = readFileSync(join(fixtures.confluence.directory, 'blobs', fixtures.confluence.manifest.catalogSha256), 'utf8');
  for (const line of page.lines) {
    if (!line.trim()) continue;
    assert.ok(!publicSpec.includes(line) && !catalog.includes(line), 'cited page text stays out of the public spec and catalog');
  }
  record('Confluence evidence, unsupported starts, public output and Markdown parity', { snapshot: confluence });

  const injected = key('policies', 'injected');
  const injectedPaths = await trace(confluence, [injected]);
  comparePaths(injectedPaths, 'confluence', '004');
  const injectedPath = injectedPaths.paths[0];
  const malicious = await reader.json('/api/assessments/preview', { snapshotId: confluence, record: {
    ...draftRecord,
    description: '<script>alert(198)</script>\n# injected heading',
    confirmedLeads: [injected],
    likelyImpacts: [{
      key: injectedPath.steps.at(-1).object, reason: '<script>alert(198)</script> | data',
      pathIds: [injectedPath.id], evidenceIris: injectedPath.steps.flatMap(step => step.evidenceIris ?? [])
    }]
  } });
  assert.ok(!malicious.markdown.includes('<script>') && !malicious.markdown.includes('\n# injected heading'));
  record('Markdown treats injected text as data');

  const requestId = 'CR-198-fixtures-' + Date.now();
  const request = { snapshotId: confluence, record: { ...draftRecord, requestId } };
  const saved = await manager.json('/api/assessments', request, { status: 201 });
  const savedPath = '/api/assessments/' + saved.id;
  const before = await reader.json(savedPath);
  const originalMarkdown = await reader.call(savedPath + '/markdown');
  const edit = { ...request, expectedVersion: saved.version };
  const endpointCases = [
    ['/api/impact/search', { query: 'expense' }], ['/api/impact/paths', { snapshotId: confluence, starts: [expense] }],
    ['/api/impact/views', { snapshotId: confluence, focus: expense, level: 'context' }],
    ['/api/assessments/preview', request], ['/api/assessments', request], ['/api/assessments'],
    [savedPath], [savedPath, edit, 'PUT'], [savedPath + '/markdown'], [savedPath + '/revisions'],
    [savedPath + '/revisions/' + saved.version], [savedPath + '/successor', {}]
  ];
  for (const [path, body, method] of endpointCases) {
    await reader.call(path, body, { method, status: 401, anonymous: true });
  }
  await reader.call('/api/assessments', request, { status: 403 });
  await reader.call(savedPath, edit, { method: 'PUT', status: 403 });
  await reader.call(savedPath + '/successor', {}, { status: 403 });
  await reader.call('/api/assessments/preview', { ...request, record: { ...request.record, approved: true } }, { status: 422 });
  record('Every assessment route requires sign-in and writes require a manager');

  await reader.page.goto(origin + '/impact');
  await reader.page.getByLabel('Change request description').fill('expense');
  await reader.page.getByRole('button', { name: 'Search', exact: true }).click();
  await reader.page.locator('.impact-leads').waitFor();
  const requestField = reader.page.getByLabel('Change request id');
  await requestField.fill(requestId);
  await requestField.press('Tab');
  await reader.page.getByRole('button', { name: 'Start assessment' }).click();
  await reader.page.getByRole('heading', { name: 'Draft impact assessment' }).waitFor();

  const meaning = fixtures.meaning.id;
  await activate(meaning);
  await reader.page.getByRole('button', { name: 'Preview' }).click();
  await reader.page.getByText('The workspace snapshot changed, so this draft can no longer be saved.', { exact: false }).waitFor();
  assert.equal(await reader.page.getByRole('button', { name: 'Preview' }).count(), 0, 'stale draft is discarded');
  const after = await reader.json(savedPath);
  assert.equal(after.pinnedToEarlierSnapshot, true);
  assert.deepEqual(after.frozen, before.frozen, 'the saved record stays frozen');
  assert.equal(await reader.call(savedPath + '/markdown'), originalMarkdown);
  const refused = await manager.json(savedPath, edit, { method: 'PUT', status: 409 });
  assert.equal(refused.code, 'snapshotMismatch');
  const successor = await manager.json(savedPath + '/successor', {});
  assert.equal(successor.snapshotId, meaning);
  assert.equal(successor.record.description, draftRecord.description);
  for (const field of ['confirmedLeads', 'rejectedLeads', 'likelyImpacts', 'unresolved'])
    assert.deepEqual(successor.record[field], []);
  assert.deepEqual(successor.record.startedFrom, { assessmentId: saved.id });
  const next = await manager.json('/api/assessments', {
    snapshotId: meaning, record: { ...successor.record, assessor: 'Acceptance assessor' }
  }, { status: 201 });
  assert.equal((await reader.json('/api/assessments/' + next.id)).startedFrom, saved.id);
  record('Snapshot change discards an open draft and preserves earlier saved evidence', { snapshot: meaning });

  const claim = key('claims', 'claim');
  const entry = key('ledger', 'entry');
  const meaningPaths = await trace(meaning, [claim]);
  comparePaths(meaningPaths, 'meaning', '001');
  const crossing = result => result.paths.flatMap(path => path.steps).find(step => step.type === 'reviewedLinkCrossing');
  assert.equal(crossing(meaningPaths).to.nodeIri, entry.nodeIri);
  assert.equal(crossing(await trace(meaning, [entry])).to.nodeIri, claim.nodeIri);
  assert.deepEqual(meaningPaths.masterList, (await search(meaning, 'claim')).masterList);
  const meaningRecord = JSON.parse(readFileSync(join(corpus, 'meaning/inputs/003/assessment-input.json'), 'utf8'));
  const crossingPath = meaningPaths.paths.find(path => path.steps.length === 1 && crossing({ paths: [path] }));
  assert.ok(crossingPath);
  const crossingPreview = await reader.json('/api/assessments/preview', { snapshotId: meaning, record: {
    ...meaningRecord,
    likelyImpacts: [{ key: entry, reason: 'Impact follows reviewed equivalence', pathIds: [crossingPath.id], evidenceIris: [] }]
  } });
  assert.match(crossingPreview.markdown, /reviewed link/i);
  assert.equal(crossing(meaningPaths).links.length, 2);

  await activate(fixtures.specialized.id);
  assert.equal(crossing(await trace(fixtures.specialized.id, [claim])).to.nodeIri, entry.nodeIri);
  const reverseSpecialization = await trace(fixtures.specialized.id, [entry]);
  assert.equal(crossing(reverseSpecialization), undefined);
  assert.ok(hasGap(reverseSpecialization, 'specialization-boundary'));
  await activate(fixtures.unlinked.id);
  comparePaths(await trace(fixtures.unlinked.id, [claim]), 'meaning', '004');
  record('Relationship directions, reviewed crossings, specialization and unlinked terms');

  await activate(fixtures.missingText.id);
  assert.ok(hasGap(await trace(fixtures.missingText.id, [expense]), 'evidence-text-unavailable'));
  record('Unavailable evidence text is disclosed');

  const paging = fixtures.paging.id;
  await activate(paging);
  const pages = [];
  let cursor;
  do {
    const result = await search(paging, 'claim', cursor);
    assert.ok(result.leads.length <= 100);
    pages.push(result.leads);
    cursor = result.nextCursor;
    assert.ok(pages.length <= 3, 'expected at most three lead pages');
  } while (cursor);
  assert.deepEqual(pages.map(rows => rows.length), [100, 100, 50]);
  const unique = new Set(pages.flat().map(lead => JSON.stringify(lead.key)));
  assert.equal(unique.size, 250);
  const firstSaved = await reader.json('/api/assessments?limit=1');
  assert.equal(firstSaved.assessments.length, 1);
  assert.ok(firstSaved.nextCursor, 'saved list offers a continuation');
  const nextSaved = await reader.json('/api/assessments?limit=1&cursor=' + encodeURIComponent(firstSaved.nextCursor));
  assert.notEqual(nextSaved.assessments[0].id, firstSaved.assessments[0].id);
  const oversizedPage = await reader.json('/api/assessments?limit=51', undefined, { status: 422 });
  assert.equal(oversizedPage.code, 'invalidLimit');
  record('Signed-in lead and assessment paging');

  const pilot = fixtures.pilot.id;
  await activate(pilot);
  const alpha = { sourceId: 'fixture/Alpha', nodeIri: 'https://alpha.example/#system' };
  const pilotPaths = await trace(pilot, [alpha]);
  comparePaths(pilotPaths, 'pilot', '003');
  assert.ok(pilotPaths.paths.some(path => path.steps.some(step => step.type === 'binding' && step.registryCommit && step.identityEvidence)));
  const codeEvidence = pilotPaths.paths.flatMap(path => path.steps.flatMap(step => step.evidence ?? []))
    .find(row => row.role === 'implementation' && row.path === 'src/app.ts');
  assert.ok(codeEvidence?.lines.length > 0, 'code citation retains the source excerpt');
  const diagram = await reader.json('/api/impact/views', { snapshotId: pilot, focus: alpha, level: 'context' });
  assert.equal(diagram.markdown, expected('pilot', '006', 'view-context.md'));
  record('Reviewed C4 binding and context diagram match the pilot');

  const reference = fixtures.reference.id;
  await activate(reference);
  const start = key('large', 'n00042');
  const query = { snapshotId: reference, query: 'claim 4' };
  const pathsRequest = { snapshotId: reference, starts: [start], maxDepth: 4 };
  await reader.call('/api/impact/search', query);
  async function p95(route, body) {
    const durations = [];
    for (let i = 0; i < 100; i++) {
      const started = performance.now();
      await reader.call(route, body);
      durations.push(performance.now() - started);
    }
    return durations.sort((a, b) => a - b)[94];
  }
  const searchP95 = await p95('/api/impact/search', query);
  const pathsP95 = await p95('/api/impact/paths', pathsRequest);
  assert.ok(searchP95 <= 2000 && pathsP95 <= 5000, 'reference p95 values ' + JSON.stringify({ searchP95, pathsP95 }));
  const bounded = await trace(reference, [start], 6);
  assert.equal(bounded.paths.length, 500);
  assert.ok(hasGap(bounded, 'paths-truncated'));
  assert.deepEqual(ids(await trace(reference, [start], 6)), ids(bounded));
  const narrow = await trace(reference, [start], 1);
  assert.ok(narrow.paths.length < 500 && !hasGap(narrow, 'paths-truncated'));
  const later = key('large', 'n00043');
  const omitted = (await trace(reference, [later], 6)).paths[0];
  assert.deepEqual(ids(await trace(reference, [start, later], 6)), ids(bounded));
  const hit = await search(reference, 'claim 4');
  const rejected = await reader.json('/api/assessments/preview', { snapshotId: reference, record: {
    schemaVersion: 2, requestId, description: 'Check the trace limit', assessor: 'Acceptance assessor',
    pins: { snapshotId: hit.pinned, masterList: { status: 'none' }, registry: null },
    traces: [{ starts: [start, later], maxDepth: 6 }], confirmedLeads: [], rejectedLeads: [], unresolved: [],
    likelyImpacts: [{
      key: omitted.steps.at(-1).object, reason: 'Path omitted from the combined trace', pathIds: [omitted.id],
      evidenceIris: omitted.steps.flatMap(step => step.evidenceIris ?? [])
    }]
  } }, { status: 422 });
  assert.equal(rejected.code, 'invalidAssessment');
  assert.match(rejected.title, /unresolved path/);
  record('Reference graph p95, depth-six path cap and omitted citation', { searchP95, pathsP95 });
} catch (error) {
  failure = error;
  throw error;
} finally {
  try {
    const current = JSON.parse(await replay('describe-current')).snapshotId;
    assert.ok([original, ...Object.values(fixtures).map(fixture => fixture.id)].includes(current),
      'A different operator selected another snapshot. Refusing to overwrite it.');
    if (current !== original) await activate(original);
    await describeFixture(replay, original);
    record('Original synthetic snapshot restored', { snapshot: original });
  } catch (restoreError) {
    throw new AggregateError([failure, restoreError].filter(Boolean),
      'Could not confirm restoration of the original synthetic snapshot ' + original);
  } finally {
    await browser.close();
  }
}
