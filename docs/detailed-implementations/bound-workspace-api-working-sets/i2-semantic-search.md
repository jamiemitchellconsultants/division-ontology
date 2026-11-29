# I2 — Exact semantic search

Delivers B9 and measures Q3 and Q4. Use the [overview](../../superpowers/plans/bound-workspace-api-working-sets/plan.md) for branch and increment checks. Work with I1's pinned profile, request vectors and database baseline.

### Task 3 — Rank keys before loading result bodies

**Files** — `runtime/RuntimeKnowledge.Store/Search.cs`, `runtime/RuntimeKnowledge.Tests/SearchTests.cs`.

**Interfaces** — Preserve `Task<SearchResult> SearchAsync(string query, int limit, CancellationToken token)`. Add a test-only fixture method in `SearchTests` that seeds the current profile and returns the previously recorded `SearchResult` for a fixed query. Keep query input and result shapes unchanged.

- [ ] Extend the existing `Scenario`, index worker and `FixtureEmbedding` setup. Seed two eligible rows with equal scores, a score exactly at the cutoff, one just below, an inactive snapshot row and a stale annotation revision with a higher score. Assign known job IDs and mark one indexing job pending. Freeze expected hit identity, score, order, text, provenance and the pending bit from the original query. Compare limits 1 and 100 and a no-match case. Make the red test assert that the selected query plan limits narrow keys before the joined result payload stage. Result parity alone is expected to pass the original query.

  ```csharp
  [Theory]
  [InlineData(1)]
  [InlineData(100)]
  public async Task RankingPreservesExactEligibilityAndTieOrder(int limit)
  {
      await using var fixture = await OpenPinnedSearchAsync();
      var actual = await fixture.Store.SearchAsync(fixture.Query, limit, CancellationToken.None);
      Assert.Equal(fixture.Expected.IndexPending, actual.IndexPending);
      Assert.Equal(fixture.Expected.Hits.Take(limit).Select(SerializeHit),
          actual.Hits.Select(SerializeHit));
      Assert.DoesNotContain(actual.Hits, hit => hit.AnnotationId == fixture.StaleId);
      Assert.Empty((await fixture.Store.SearchAsync(fixture.NoMatch, limit, CancellationToken.None)).Hits);
      Assert.True(await fixture.RankedLimitPrecedesPayloadReadsAsync(limit));
  }
  ```

  Serialize hits with `WorkspaceJson.Options`. Verify query shape using the production SQL and seeded plan rather than relying on planner aliases or node numbering. Keep the exact current `1 - (embedding <=> vector)` expression and filter score at the same cutoff.

- [ ] Run `bash deploy/workspace/database/test-db.sh run dotnet test runtime/RuntimeKnowledge.Tests --filter FullyQualifiedName~SearchTests`. Expect the ranking-shape assertion to fail.
- [ ] Keep the eligibility joins but select only job ID, published-record key, optional annotation identity and score in the ranking stage. Limit by score descending then job ID ascending. Join the bounded winners back to the three payload sources in the same repeatable-read transaction. Emit the exact chosen score and tie order. Keep both existing index-pending checks and the profile revalidation/retry.
- [ ] Re-run the scoped command. Confirm the new shape and all original search scenarios pass. Keep the old and new `EXPLAIN` summaries with the qualification evidence.
- [ ] Commit `perf(search): hydrate semantic hits after exact ranking` and push.

### Task 4 — Qualify exact query cost

**Files** — `deploy/workspace/verify-working-set.mjs`, `test/workspace-working-set.test.mjs`.

**Interfaces** — `compareSemanticRuns(baseline, candidate)` consumes four workload groups with `{ eligible, concurrency, count, peakAboveIdleBytes, tempBytes, p95Ms, parityDigest }` plus the validated metadata from Task 2.

- [ ] Add a test with matching digests and groups for 10,000 and 20,000 vectors at one and four concurrent requests, with 100 requests each. Expect a candidate at the baseline and budget to pass. In separate variants, lower count to 99, change the pending/hit digest, exceed the DB budget by a byte, or increase temporary bytes or p95. Each must fail with the named measure.

  ```js
  test('qualification compares the same deployed workloads at both sizes', () => {
    const groups = [10_000, 20_000].flatMap(eligible => [1, 4].map(concurrency => ({
      eligible, concurrency, count: 100, peakAboveIdleBytes: 64 * 1024 ** 2,
      tempBytes: 4096, p95Ms: 25, parityDigest: 'a'.repeat(64)
    })));
    const baseline = pinnedRun({ groups, dbBudgetBytes: 64 * 1024 ** 2 });
    const candidate = pinnedRun({ groups, release: 'candidate' });
    assert.doesNotThrow(() => compareSemanticRuns(baseline, candidate));
    for (const [field, value, error] of [
      ['count', 99, /count/], ['parityDigest', 'b'.repeat(64), /parity/],
      ['peakAboveIdleBytes', 64 * 1024 ** 2 + 1, /budget/],
      ['tempBytes', 4097, /temporary/], ['p95Ms', 26, /p95/]
    ]) {
      const modified = [{ ...groups[0], [field]: value }, ...groups.slice(1)];
      assert.throws(() => compareSemanticRuns(baseline, { ...candidate, groups: modified }), error);
    }
  });
  ```

  Define `pinnedRun` in the test module from the matching release/environment/profile/fixture metadata in Task 2.

- [ ] Run `node --test test/workspace-working-set.test.mjs`. Expect missing comparison support.
- [ ] Validate sample identity, compare computed p95 and temporary I/O by group and reject any peak above the published budget. Run the deployed database comparison with the same data, profile, warm-up and settings. Enable `pg_stat_statements` before both runs and record temporary-block deltas, high-water above idle and per-statement timing. Do not use averages as p95. Record release and evidence locations for review.
- [ ] Re-run the Node test and compare the qualification files. Record any live-environment dependency against the evidence status.
- [ ] Commit `test(search): qualify exact semantic query cost` and push. Run increment checks and stop after green CI and the I2 handoff.
