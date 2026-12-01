import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { chromium } from 'playwright';
import { runImpactCli } from '../../src/c4/engine.mjs';
import { prepareCrossingImpactFixture, preparePagingImpactFixture } from './impact-fixture-bundles.mjs';
import { describeFixture } from './verify-replay.mjs';

const exec = promisify(execFile);
const composeFile = fileURLToPath(new URL('./local/compose.yml', import.meta.url));

async function coldApi(project) {
  const compose = ['compose', '--project-name', project, '-f', composeFile];
  try {
    await exec('docker', [...compose, 'restart', 'api'], { timeout: 60_000 });
  } catch {
    throw new Error('Could not restart the disposable workspace API.');
  }
  for (let attempt = 0; attempt < 30; attempt++) {
    try {
      await exec('docker', [...compose, 'exec', '-T', 'api', 'curl', '-fsS', 'http://127.0.0.1:8080/health'],
        { timeout: 3_000 });
      return;
    } catch {
      await delay(1_000);
    }
  }
  throw new Error('The disposable workspace API did not become ready.');
}

async function localWalkthrough(check) {
  const origin = new URL(process.env.WORKSPACE_VERIFY_ORIGIN);
  const project = process.env.COMPOSE_PROJECT_NAME ?? '';
  if (origin.protocol !== 'http:' || origin.hostname !== 'workspace.localhost' ||
      origin.username || origin.password || origin.pathname !== '/' ||
      origin.port !== process.env.WORKSPACE_PORT || !/^workspace-demo-[a-f0-9]{10}$/.test(project)) {
    throw new Error('Use the origin and Compose project from the disposable Mac workspace.');
  }
  const evidence = process.env.WORKSPACE_SCENARIO_DIR;
  const username = process.env.WORKSPACE_VERIFY_READER_USERNAME;
  const password = process.env.WORKSPACE_VERIFY_READER_PASSWORD;
  if (!evidence || !username || !password) throw new Error('Supply the scenario directory and fixture reader settings.');
  const snapshot = (await readFile(join(evidence, 'snapshot'), 'utf8')).trim();
  if (!/^[a-f0-9]{64}$/.test(snapshot)) throw new Error('Supply the pinned fixture manifest.');
  const compose = ['compose', '--project-name', project, '-f', composeFile];
  let binding;
  try {
    binding = (await exec('docker', [...compose, 'port', 'web', origin.port], { timeout: 10_000 })).stdout.trim();
  } catch {
    throw new Error('Could not find the published port for the disposable workspace.');
  }
  const loopback = [`127.0.0.1:${origin.port}`, `[::1]:${origin.port}`];
  const bindings = binding.split('\n').map(line => line.trim()).filter(Boolean);
  assert.ok(bindings.length > 0 && bindings.every(line => loopback.includes(line)),
    'The browser origin must belong to the selected Compose project.');

  const browser = await chromium.launch();
  try {
    async function signIn(user, secret) {
      const signedIn = await browser.newPage();
      await signedIn.goto(origin.href);
      await signedIn.getByRole('button', { name: 'Sign in to the workspace' }).click();
      await signedIn.locator('#username').fill(user);
      await signedIn.locator('#password').fill(secret);
      await signedIn.locator('#kc-login').click();
      await signedIn.getByRole('heading', { name: 'Published inventory' }).waitFor();
      await signedIn.goto(new URL('/impact', origin).href);
      return signedIn;
    }
    const page = await signIn(username, password);

    async function searchInBrowser(query, current = page) {
      const response = current.waitForResponse(received => received.request().method() === 'POST' &&
        new URL(received.url()).pathname === '/api/impact/search');
      await current.getByLabel('Change request description').fill(query);
      await current.getByRole('button', { name: 'Search', exact: true }).click();
      const found = await response;
      if (!found.ok()) throw new Error(`Impact search returned HTTP ${found.status()}.`);
      return found;
    }

    async function signedRequest(searchResponse, method, path, data) {
      const { authorization } = await searchResponse.request().allHeaders();
      if (!authorization) throw new Error('The impact request did not use a workspace session.');
      return page.request.fetch(new URL(path, origin).href, { method, data, headers: { authorization } });
    }
    const postWithReader = (response, path, data) => signedRequest(response, 'POST', path, data);

    const originalResponse = await searchInBrowser('ecommerce');
    const original = await originalResponse.json();
    assert.equal(original.snapshotId, snapshot, 'Start from the pinned synthetic snapshot.');
    assert(original.pinned.sources.length && original.pinned.sources.every(source => source.id.startsWith('fixture/')),
      'The original snapshot must use synthetic sources.');

    const session = { project, evidence, snapshot, page, searchInBrowser, postWithReader, originalResponse, original };
    if (check === 'B2' || check === 'B3') {
      await (check === 'B2' ? snapshotChange : leadPaging)(session);
      return;
    }
    if (check === 'B4') {
      await traceParity(session);
      return;
    }
    if (check === 'B5') {
      const manager = process.env.WORKSPACE_VERIFY_MANAGER_USERNAME;
      const managerPassword = process.env.WORKSPACE_VERIFY_MANAGER_PASSWORD;
      if (!manager || !managerPassword) throw new Error('Supply the fixture manager settings.');
      const managerPage = await signIn(manager, managerPassword);
      const managerSession = await searchInBrowser('ecommerce', managerPage);
      const asReader = (method, path, data) => signedRequest(originalResponse, method, path, data);
      const asManager = (method, path, data) => signedRequest(managerSession, method, path, data);
      await assessmentRoundTrip(session, asReader, asManager);
      return;
    }

    await coldApi(project);
    const cold = await searchInBrowser('ecommerce');
    const coldSearch = await cold.text();
    const search = JSON.parse(coldSearch);
    const starts = search.leads.filter(lead => lead.supported).slice(0, 10).map(lead => lead.key);
    if (search.snapshotId !== snapshot || !starts.length) throw new Error('Cold search did not return supported leads on the pinned snapshot.');
    async function request(path, data) {
      const response = await postWithReader(cold, path, data);
      if (!response.ok()) throw new Error(`${path} returned HTTP ${response.status()}.`);
      return response.text();
    }

    const warmSearch = await request('/api/impact/search', cold.request().postDataJSON());
    if (coldSearch !== warmSearch) throw new Error('Cold and warm search responses differ.');

    await coldApi(project);
    const traceRequest = { snapshotId: snapshot, starts, maxDepth: 4 };
    const coldTrace = await request('/api/impact/paths', traceRequest);
    const trace = JSON.parse(coldTrace);
    if (trace.snapshotId !== snapshot || !trace.paths.length) throw new Error('Cold trace did not return paths on the pinned snapshot.');
    const warmTrace = await request('/api/impact/paths', traceRequest);
    if (coldTrace !== warmTrace) throw new Error('Cold and warm trace responses differ.');

    const hash = body => createHash('sha256').update(body).digest('hex');
    const result = { check: 'B1', observedAt: new Date().toISOString(), snapshot,
      searchDigest: hash(coldSearch), traceDigest: hash(coldTrace) };
    await writeFile(join(evidence, 'b1-walkthrough.json'), JSON.stringify(result, null, 2) + '\n');
  } finally {
    await browser.close();
  }
}

async function withPagingSnapshot({ project, evidence, snapshot }, options, run) {
  return withWalkthroughSnapshot({ project, evidence, snapshot },
    directory => preparePagingImpactFixture(directory, options), run);
}

async function withWalkthroughSnapshot({ project, evidence, snapshot }, prepare, run) {
  const compose = ['compose', '--project-name', project, '-f', composeFile];
  async function worker(service, args, options = []) {
    return (await exec('docker', [...compose, 'run', '--rm', '--no-deps', '-T', ...options, service, ...args],
      { timeout: 120_000 })).stdout;
  }
  const describe = expected => describeFixture((...args) => worker('replay', args), expected);
  async function activate(expected) {
    for (let attempt = 1; ; attempt++) {
      try {
        await worker('publisher', ['activate', expected]);
        return;
      } catch (error) {
        if (attempt === 40 || !/^snapshotIndexPending:/m.test(error.stderr ?? '')) {
          throw new Error(`Could not activate synthetic snapshot ${expected}.`);
        }
        await delay(3_000);
      }
    }
  }

  await describe(snapshot);
  const scratch = await mkdtemp(join(evidence, 'impact-fixture-'));
  let needsRestore = false;
  async function restore() {
    await activate(snapshot);
    await describe(snapshot);
    needsRestore = false;
  }
  try {
    const fixture = await prepare(join(scratch, 'bundle'));
    assert(fixture.manifest.sources.length && fixture.manifest.sources.every(source => source.id.startsWith('fixture/')),
      'Stage only a synthetic bundle.');
    await worker('publisher', ['upload', '/bundle'], ['--volume', `${fixture.directory}:/bundle:ro`]);
    await worker('publisher', ['stage', fixture.id]);
    needsRestore = true;
    await activate(fixture.id);
    await describe(fixture.id);
    return await run(fixture, restore, scratch);
  } finally {
    try {
      if (needsRestore) await restore();
    } finally {
      await rm(scratch, { recursive: true, force: true });
    }
  }
}

async function snapshotChange(session) {
  const { evidence, snapshot, page, searchInBrowser, postWithReader, original: baselineB } = session;
  assert(baselineB.leads.length, 'Expected leads on the original fixture.');

  const result = await withPagingSnapshot(session, {}, async (paging, restore) => {
    await page.reload();

    const responseOnA = await searchInBrowser('claim');
    const baselineA = await responseOnA.json();
    assert.equal(baselineA.snapshotId, paging.id, 'Expected search on the paging snapshot.');
    assert(baselineA.nextCursor, 'Expected a cursor on the paging snapshot.');
    const requestId = page.getByLabel('Change request id');
    await requestId.fill('B2 snapshot change');
    await requestId.press('Tab');
    await page.getByRole('button', { name: 'Start assessment', exact: true }).click();
    await page.getByRole('heading', { name: 'Draft impact assessment' }).waitFor();

    const path = '/api/impact/search';
    const pinnedQuery = { query: 'claim', snapshotId: paging.id };
    const [read, activation] = await Promise.allSettled([
      postWithReader(responseOnA, path, pinnedQuery),
      restore()
    ]);
    if (activation.status === 'rejected') throw activation.reason;
    if (read.status === 'rejected') throw read.reason;
    const duringSwitch = read.value;
    if (duringSwitch.ok()) {
      assert.deepEqual(await duringSwitch.json(), baselineA, 'A successful read during the switch must remain pinned to A.');
    } else {
      assert.equal(duringSwitch.status(), 409, 'A refused read during the switch must return 409.');
      assert.equal((await duringSwitch.json()).code, 'snapshotChanged');
    }

    const stalePage = await postWithReader(responseOnA, path, { ...pinnedQuery, cursor: baselineA.nextCursor });
    assert.equal(stalePage.status(), 409, 'The earlier cursor must be refused after activation.');
    const pageProblem = await stalePage.json();
    assert.equal(pageProblem.code, 'snapshotChanged');
    assert(!('leads' in pageProblem), 'The refused cursor must not disclose partial leads.');

    const preview = page.waitForResponse(response => new URL(response.url()).pathname === '/api/assessments/preview');
    await page.getByRole('button', { name: 'Preview', exact: true }).click();
    const staleDraft = await preview;
    assert.equal(staleDraft.status(), 409, 'The earlier draft must be refused after activation.');
    assert.equal((await staleDraft.json()).code, 'snapshotChanged');
    await page.getByText('The workspace snapshot changed, so this draft can no longer be saved.', { exact: false }).waitFor();

    const fresh = await postWithReader(responseOnA, path, { query: 'ecommerce' });
    assert.equal(fresh.status(), 200, 'A fresh search must succeed after activation.');
    assert.deepEqual(await fresh.json(), baselineB, 'The fresh result must match B and its original source revisions.');
    return { check: 'B2', observedAt: new Date().toISOString(), earlierSnapshot: paging.id,
      activeSnapshot: snapshot, readDuringSwitch: duringSwitch.status(), staleCursor: 409, staleDraft: 409 };
  });
  await writeFile(join(evidence, 'b2-walkthrough.json'), JSON.stringify(result, null, 2) + '\n');
}

async function leadPaging(session) {
  const { evidence, page, searchInBrowser, postWithReader } = session;
  const path = '/api/impact/search';
  const corpus = new URL('../../test/impact-corpus/paging/expected/000/candidates.json', import.meta.url);
  const expected = JSON.parse(await readFile(corpus, 'utf8'));
  const omitNulls = object => Object.fromEntries(Object.entries(object).filter(([, value]) => value !== null));

  async function readPages(paging) {
    await page.reload();
    const response = await searchInBrowser('claim');
    const first = await response.json();
    const results = [];
    const counts = [];
    const visited = new Set();
    let current = first;
    for (;;) {
      assert.equal(current.snapshotId, paging.id, 'Every page must use the paging snapshot.');
      assert.deepEqual(current.pinned, first.pinned, 'All pages must carry the same source revisions.');
      assert.deepEqual(current.gaps, first.gaps, 'All pages must carry the same search-wide gaps.');
      assert.deepEqual(current.coverage, first.coverage, 'All pages must carry the same coverage.');
      assert(current.leads.length > 0 && current.leads.length <= 100, 'Each page must contain between one and 100 leads.');
      results.push(...current.leads);
      counts.push(current.leads.length);
      if (!current.nextCursor) break;
      assert(!visited.has(current.nextCursor), 'The cursor must advance.');
      visited.add(current.nextCursor);
      const next = await postWithReader(response, path, { query: 'claim', snapshotId: paging.id, cursor: current.nextCursor });
      assert.equal(next.status(), 200, 'The next page must succeed.');
      current = await next.json();
    }
    assert.deepEqual(counts, [100, 100, 50], 'Expected the three pinned fixture pages.');
    return { response, first, results, counts };
  }

  const pinned = await withPagingSnapshot(session, {}, async paging => {
    const { response, first, results, counts } = await readPages(paging);
    assert.deepEqual(first.pinned, expected.snapshotId, 'The source revisions must match the corpus baseline.');
    assert.deepEqual(first.coverage.map(omitNulls), expected.coverage, 'Coverage must match the corpus baseline.');
    assert.deepEqual(first.gaps.map(omitNulls), expected.gaps, 'Gaps must match the corpus baseline.');
    assert.deepEqual(results.map(omitNulls), expected.leads, 'The combined leads must match the corpus baseline in order.');

    const lead = expected.leads[49];
    const tokenQuery = '049 acceptance';
    const token = await postWithReader(response, path, { query: tokenQuery, snapshotId: paging.id });
    assert.equal(token.status(), 200, 'The token query must succeed.');
    assert.deepEqual((await token.json()).leads.map(omitNulls), [{ ...lead, matchKind: 'token' }],
      'The token query must return the pinned lead with token match rank.');
    const exact = await postWithReader(response, path, { exactIri: lead.key.nodeIri, snapshotId: paging.id });
    assert.equal(exact.status(), 200, 'The exact IRI query must succeed.');
    assert.deepEqual((await exact.json()).leads.map(omitNulls), [{ ...lead, matchKind: 'exact-iri' }],
      'The IRI must return the pinned lead with exact match rank.');

    for (const data of [{ query: tokenQuery, cursor: first.nextCursor }, { query: 'claim', cursor: '!' }]) {
      const refused = await postWithReader(response, path, { ...data, snapshotId: paging.id });
      assert.equal(refused.status(), 422, 'Malformed or mismatched cursors must be refused.');
      assert.equal((await refused.json()).code, 'invalidCursor');
    }
    return { snapshot: paging.id, counts };
  });

  const evidenceSnapshot = await withPagingSnapshot(session, { pageEvidence: true }, async paging => {
    const { first, results } = await readPages(paging);
    assert.deepEqual(results.map(lead => lead.key), expected.leads.map(lead => lead.key),
      'The additional evidence must preserve the baseline lead order.');
    assert(first.leads.some(lead => lead.pageEvidence?.some(item =>
      item.title === 'First claim' && item.lines?.includes('First claim citation.'))),
      'The first page must show its verified page evidence.');
    assert(first.gaps.some(gap => gap.evidenceIri === 'https://example.test/paging/graph#late-page' &&
      gap.code === 'evidence-text-unavailable'), 'The first page must disclose the evidence gap from a later lead.');
    return paging.id;
  });

  const result = { check: 'B3', observedAt: new Date().toISOString(), ...pinned, evidenceSnapshot,
    tokenAndExactIri: 'match', invalidCursors: 422, laterEvidenceGap: 'present on every page' };
  await writeFile(join(evidence, 'b3-walkthrough.json'), JSON.stringify(result, null, 2) + '\n');
}

function comparableTrace(trace) {
  function normalize(value) {
    if (Array.isArray(value)) return value.map(normalize);
    if (!value || typeof value !== 'object') return value;
    const result = {};
    for (const [key, item] of Object.entries(value)) {
      if (item === null) continue;
      if (key === 'limit' && value.code === 'paths-truncated') continue;
      // The signed-in API puts excerpts on evidence records as well as page details.
      // The CLI shares page excerpts but does not emit the extra API field.
      if (key === 'lines' && value.role) continue;
      result[key] = normalize(item);
    }
    return result;
  }
  return normalize({ paths: trace.paths, coverage: trace.coverage, gaps: trace.gaps,
    notFollowed: trace.notFollowed ?? [] });
}

async function traceParity(session) {
  const { evidence, originalResponse: signedIn, postWithReader } = session;
  const start = (source, node) => ({
    sourceId: `fixture/${source}`, nodeIri: `https://example.test/${source}/graph#${node}`
  });
  async function trace(fixture, scratch, key, maxDepth) {
    runImpactCli(['paths', '--bundle', fixture.directory, '--manifest', fixture.id, '--staging', scratch,
      '--start', `${key.sourceId}=${key.nodeIri}`, '--max-depth', String(maxDepth)]);
    const cli = JSON.parse(await readFile(join(scratch, 'paths.json'), 'utf8'));
    const response = await postWithReader(signedIn, '/api/impact/paths', { snapshotId: fixture.id, starts: [key], maxDepth });
    assert.equal(response.status(), 200, 'The signed-in trace must succeed.');
    const api = await response.json();
    assert.equal(api.snapshotId, fixture.id, 'The trace must keep its pinned snapshot.');
    assert.deepEqual(api.pinned, cli.snapshotId, 'API and CLI must use the same source revisions.');
    assert.deepEqual(comparableTrace(api), comparableTrace(cli), 'API and CLI paths and diagnostics must match.');
    return api;
  }

  const counts = await withWalkthroughSnapshot(session,
    directory => preparePagingImpactFixture(directory, { pageEvidence: true, traceBoundaries: true }),
    async (fixture, _, scratch) => {
      const results = [];
      for (const available of [499, 500, 501]) {
        const key = start('paging', `hub-${available}`);
        const result = await trace(fixture, scratch, key, 1);
        assert.equal(result.paths.length, Math.min(available, 500), 'The path count must fit the boundary.');
        const expectedNodes = Array.from({ length: Math.min(available, 500) }, (_, index) =>
          start('paging', `claim-${String(index).padStart(3, '0')}`).nodeIri);
        assert.deepEqual(result.paths.map(path => path.steps[0].object?.nodeIri), expectedNodes,
          'The retained paths must be the expected ordered prefix.');
        assert.equal(result.gaps.filter(gap => gap.code === 'paths-truncated').length, available === 501 ? 1 : 0,
          'Only the case with a 501st path must report truncation.');
        assert(!result.paths.some(path => path.steps.some(step => step.object?.nodeIri === key.nodeIri)),
          'The self-cycle must not produce a path.');
        if (available === 501) {
          assert(result.gaps.some(gap => gap.code === 'evidence-text-unavailable'),
            'The trace must disclose the missing evidence.');
        }
        assert(result.paths.some(path => path.steps.some(step => step.evidence?.some(item =>
          item.page?.lines?.includes('First claim citation.')))), 'The trace must retain verified page evidence.');
        results.push({ snapshot: fixture.id, available, returned: result.paths.length });
      }
      return results;
    });

  const crossings = [];
  for (const specialized of [false, true]) {
    const outcome = await withWalkthroughSnapshot(session, directory => prepareCrossingImpactFixture(directory, specialized),
      async (fixture, _, scratch) => {
        const claim = start('claims', 'claim');
        const entry = start('ledger', 'entry');
        const forward = await trace(fixture, scratch, claim, 4);
        const reverse = await trace(fixture, scratch, entry, 4);
        if (!specialized) {
          const corpus = new URL('../../test/impact-corpus/meaning/expected/001/paths.json', import.meta.url);
          const baseline = JSON.parse(await readFile(corpus, 'utf8'));
          assert.deepEqual(comparableTrace(forward), comparableTrace(baseline),
            'The exact crossing must match the pinned corpus trace.');
        }
        const crosses = (result, to) => result.paths.some(path => path.steps.some(step =>
          step.type === 'reviewedLinkCrossing' && step.to?.nodeIri === to.nodeIri));
        assert(crosses(forward, entry), 'The reviewed crossing must reach the ledger.');
        assert.equal(crosses(reverse, claim), !specialized, 'Specialization must refuse the reverse crossing.');
        return { snapshot: fixture.id, specialized, forward: true, reverse: !specialized };
      });
    crossings.push(outcome);
  }
  const result = { check: 'B4', observedAt: new Date().toISOString(), counts, crossings, apiAndCli: 'match' };
  await writeFile(join(evidence, 'b4-walkthrough.json'), JSON.stringify(result, null, 2) + '\n');
}

async function assessmentRoundTrip(session, asReader, asManager) {
  const assessments = '/api/assessments';
  const key = node => ({ sourceId: 'fixture/paging', nodeIri: `https://example.test/paging/graph#${node}` });
  async function json(request, method, path, body, status = 200) {
    const response = await request(method, path, body);
    assert.equal(response.status(), status, `${method} ${path} must return ${status}.`);
    return response.json();
  }

  const result = await withPagingSnapshot(session,
    { pageEvidence: true, traceBoundaries: true, assessmentTail: true }, async (fixture, _, scratch) => {
      const cli = ['--bundle', fixture.directory, '--manifest', fixture.id, '--staging', scratch];
      const description = join(scratch, 'description.txt');
      await writeFile(description, 'Review a synthetic assessment with five traces.\n');
      runImpactCli(['assessment-init', ...cli, '--request-id', `B5-local-${Date.now()}`, '--description-file', description]);
      const draftPath = join(scratch, 'assessment.json');
      const draft = JSON.parse(await readFile(draftPath, 'utf8'));
      draft.assessor = 'Workspace acceptance operator';
      draft.traces = Array.from({ length: 5 }, (_, trace) => ({
        starts: [key('hub-501'), ...Array.from({ length: 18 }, (_, index) =>
          key(`claim-${String(18 * trace + index).padStart(3, '0')}`)), key('tail-start')],
        maxDepth: 6
      }));

      async function trace(starts, maxDepth) {
        return json(asReader, 'POST', '/api/impact/paths', { snapshotId: fixture.id, starts, maxDepth });
      }
      const tail = await trace([key('tail-start')], 1);
      assert.equal(tail.paths.length, 1, 'The later start must have its own valid path.');
      const [excluded] = tail.paths;
      const capped = await trace(draft.traces[4].starts, 6);
      assert.equal(capped.paths.length, 500, 'The fifth trace must fill the path limit.');
      assert(capped.gaps.some(gap => gap.code === 'paths-truncated'), 'The capped trace must report truncation.');
      assert(!capped.paths.some(path => path.id === excluded.id), 'The later path must fall outside the trace limit.');
      const [selected] = capped.paths;
      const step = selected.steps.at(-1);
      draft.likelyImpacts = [{ key: step.object, reason: 'A retained cited impact', pathIds: [selected.id],
        evidenceIris: step.evidenceIris }];

      const body = record => ({ snapshotId: fixture.id, record });
      const list = () => json(asReader, 'GET', `${assessments}?limit=1`);
      async function preview(record) {
        await writeFile(draftPath, JSON.stringify(record));
        runImpactCli(['assessment-render', ...cli, '--input', draftPath]);
        const markdown = await readFile(join(scratch, 'assessment.md'), 'utf8');
        const candidate = await json(asReader, 'POST', `${assessments}/preview`, body(record));
        assert.equal(candidate.markdown, markdown, 'Preview Markdown must match the CLI bytes.');
        const digest = /^Assessment digest: ([a-f0-9]{64})$/m.exec(markdown)?.[1];
        assert(digest, 'The CLI must return a frozen digest.');
        assert.equal(candidate.digest, digest, 'The API and CLI must freeze the same content.');
        assert.equal(candidate.frozen.digest, digest);
        assert.deepEqual(candidate.frozen.paths.map(path => path.id), [selected.id], 'The frozen preview must retain its citation.');
        return candidate;
      }

      const before = await list();
      const firstPreview = await preview(draft);
      assert.deepEqual(await list(), before, 'Preview must not save an assessment.');
      const saved = await json(asManager, 'POST', assessments, body(draft), 201);
      assert.equal(saved.version, 1, 'Save must create the first revision.');
      const savedPath = `${assessments}/${saved.id}`;
      const read = () => json(asReader, 'GET', savedPath);
      const revisions = async () => (await json(asReader, 'GET', `${savedPath}/revisions`)).revisions;
      const checkSaved = (stored, expected) => {
        assert.deepEqual(stored.frozen, expected.frozen, 'Stored and previewed frozen content must match.');
        assert.equal(stored.markdown, expected.markdown, 'Stored and previewed Markdown must match.');
      };
      checkSaved(await read(), firstPreview);
      assert.deepEqual((await revisions()).map(item => item.version), [1]);

      const editedDraft = { ...draft, description: 'Review the edited synthetic assessment.' };
      const editPreview = await preview(editedDraft);
      assert.deepEqual((await revisions()).map(item => item.version), [1], 'Preview must not add a revision.');
      const edit = record => ({ ...body(record), expectedVersion: 1 });
      const edited = await json(asManager, 'PUT', savedPath, edit(editedDraft));
      assert.equal(edited.version, 2, 'A valid edit must create the next revision.');
      checkSaved(await read(), editPreview);

      const validImpact = draft.likelyImpacts[0];
      const invalid = [
        [{ ...validImpact, key: excluded.steps[0].object, pathIds: [excluded.id],
          evidenceIris: excluded.steps[0].evidenceIris }, 'unresolved path'],
        [{ ...validImpact, evidenceIris: excluded.steps[0].evidenceIris }, 'unresolved evidence']
      ];
      const editRefusal = record => ({ ...body(record), expectedVersion: edited.version });
      const beforeRefusals = await list();
      for (const [impact, reason] of invalid) {
        const record = { ...draft, requestId: `${draft.requestId}-${reason.replace(' ', '-')}`, likelyImpacts: [impact] };
        const editRecord = { ...record, requestId: draft.requestId };
        const problems = [
          await json(asReader, 'POST', `${assessments}/preview`, body(record), 422),
          await json(asManager, 'POST', assessments, body(record), 422),
          await json(asManager, 'PUT', savedPath, editRefusal(editRecord), 422)
        ];
        for (const problem of problems) {
          assert.equal(problem.code, 'invalidAssessment');
          assert.match(problem.title, new RegExp(reason), 'The refusal must identify the uncitable input.');
        }
      }
      assert.deepEqual(await list(), beforeRefusals, 'Refused saves must not add assessments.');
      assert.deepEqual((await revisions()).map(item => item.version), [1, 2], 'Refused edits must not add revisions.');
      checkSaved(await read(), editPreview);
      return { check: 'B5', observedAt: new Date().toISOString(), snapshot: fixture.id, assessmentId: saved.id,
        traceCount: 5, startsPerTrace: 20, depth: 6, previewDigest: firstPreview.digest,
        editedDigest: editPreview.digest, revisions: [1, 2], refusedOperations: 6 };
    });
  await writeFile(join(session.evidence, 'b5-walkthrough.json'), JSON.stringify(result, null, 2) + '\n');
}

const check = process.argv[2] ?? 'B1';
const checks = new Set(['B1', 'B2', 'B3', 'B4', 'B5']);
if (!checks.has(check) || process.argv.length > 3) {
  console.error('Supply B1, B2, B3, B4 or B5.');
  process.exitCode = 1;
} else {
  localWalkthrough(check).catch(error => {
    console.error(`FAIL ${check}. ${error.message.split('\n')[0]}`);
    process.exitCode = 1;
  });
}
