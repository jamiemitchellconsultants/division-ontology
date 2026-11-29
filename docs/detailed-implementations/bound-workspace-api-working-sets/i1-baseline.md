# I1 — Authentication and measurement baseline

Use the [overview](../../superpowers/plans/bound-workspace-api-working-sets/plan.md) for build branch, global checks and commit discipline. This increment is the walking skeleton. Establish a complete signed-in request through the existing deployment and a pinned baseline that later increments can compare.

### Task 1 — Verify the existing deployment path

**Files** — Create `deploy/workspace/verify-working-set.mjs` and `test/workspace-working-set.test.mjs`.

**Interfaces** — Export `runSmoke({ baseUrl, token, expectedRelease, readRelease, fetchImpl })`. Return `{ release, healthStatus, readerStatus, anonymousStatus }`. The CLI reads auth from the environment or the existing verifier's sign-in flow. The release resolver reads the deployment identity independently from the run's expected release.

- [ ] Add a test to the new test file using the Node test runner. Stub responses to GET `/health` and GET `/api/session`. Expect a 200 for health, a 200 for the authenticated session and a 401 for the anonymous session. Use fake signed-in credentials. Check that the anonymous request has no Authorization header and the result contains no token.

  ```js
  import assert from 'node:assert/strict';
  import test from 'node:test';
  import { runSmoke } from '../deploy/workspace/verify-working-set.mjs';

  test('pins release and checks the protected boundary', async () => {
    const calls = [];
    const fetchImpl = async (url, options = {}) => {
      const path = new URL(url).pathname;
      const token = new Headers(options.headers).get('authorization');
      calls.push([path, token]);
      return new Response(null, { status: path === '/health' || token ? 200 : 401 });
    };
    const options = {
      baseUrl: 'https://workspace.test', token: 'fixture',
      expectedRelease: 'release-a', readRelease: async () => 'release-a', fetchImpl
    };
    assert.deepEqual(await runSmoke(options), {
      release: 'release-a', healthStatus: 200, readerStatus: 200, anonymousStatus: 401
    });
    assert.deepEqual(calls, [['/health', null], ['/api/session', 'Bearer fixture'], ['/api/session', null]]);
    await assert.rejects(runSmoke({ ...options, expectedRelease: 'release-b' }), /release/);
  });
  ```

- [ ] Run `node --test test/workspace-working-set.test.mjs`. Expect the missing export or module to fail.
- [ ] Implement the smoke. Reuse the authenticated fixture convention in `deploy/workspace/verify-impact-fixtures.mjs`. Identify API release from deployed package/image metadata. Make HTTP failures and release mismatch explicit failures. Put the smoke on the existing verifier path and reuse the Node CI test job.
- [ ] Run the scoped test. Use the smoke against the isolated signed-in environment. Record the release and outcomes without logging auth or evidence.
- [ ] Commit `test(workspace): establish working-set deployment smoke` and push.

### Task 2 — Pin the qualification baseline

**Files** — Extend both Task 1 files and `runtime/RuntimeKnowledge.Tests/Impact/LargeModel.cs`. Store fixture manifest hashes and safe run metadata with the harness output, outside tracked release artefacts.

**Interfaces** — `validateRun(record, baseline?)` accepts `{ release, environment, phase, fixtureDigest, profileDigest, vectorDigest, workloads, dbBudgetBytes }`. An environment is `aws`, `home-lab` or `local`. A workload sample includes a request ID, named case, concurrency, status, elapsed milliseconds and available metrics. Baseline matching compares fixture, profile, vectors, environment and case parameters. Candidate results may have a different release.

- [ ] Add a test using a synthetic baseline and candidate with a matching fixture and profile. Verify that invalid fixture digests, missing workload outcomes, an error status and a missing Q3 baseline budget are rejected. Test that a local or simulated row cannot satisfy the AWS qualification.

  ```js
  test('matching and successful workload evidence is required', () => {
    const baseline = {
      release: 'baseline', environment: 'aws', phase: 'baseline',
      fixtureDigest: 'a'.repeat(64), profileDigest: 'b'.repeat(64),
      vectorDigest: 'c'.repeat(64), dbBudgetBytes: 64 * 1024 ** 2,
      workloads: [{ requestId: 'r1', case: 'semantic-10000-c1', concurrency: 1,
        status: 200, elapsedMs: 10 }]
    };
    const run = { ...baseline, release: 'candidate', phase: 'candidate' };
    assert.doesNotThrow(() => validateRun(run, baseline));
    assert.throws(() => validateRun({ ...run, fixtureDigest: 'd'.repeat(64) }, baseline), /fixture/);
    assert.throws(() => validateRun({ ...run, workloads: [] }, baseline), /workload/);
    assert.throws(() => validateRun({ ...run, workloads: [{ ...run.workloads[0], status: 502 }] }, baseline), /status/);
    assert.throws(() => validateRun(run, { ...baseline, dbBudgetBytes: undefined }), /budget/);
    assert.throws(() => validateRun({ ...run, environment: 'local' }, baseline), /environment/);
  });
  ```

- [ ] Run the Node test and capture the failure for the new validator.
- [ ] Pin input digests without writing contribution or evidence content to logs. Record the pre-change release, the reference and doubled impact fixture identities and semantic fixture vectors. Capture existing outputs or digests for lead pages, paths, gaps and assessment Markdown before switching the runtime. Use synthetic fixture content. Tag cases with sample count, graph and evidence sizes, and concurrency. For Q3 record PostgreSQL idle/peak, temporary-block deltas and latency under the same warmed configuration. Publish the numeric baseline database budget before candidate qualification. Treat a baseline failure as a recorded outcome distinct from a passing candidate.
- [ ] Repeat fixture generation and verify identical digests. Run the smoke and Node tests, retain the baseline run IDs, and record any unrun live evidence explicitly.
- [ ] Commit `test(workspace): record working-set baseline matrix` and push. Run the increment checks and stop for green CI and the I1 handoff.
