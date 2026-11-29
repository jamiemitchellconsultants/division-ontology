# I4 — Indexed impact reads and cutover

Delivers B1–B5 under Q1, Q2 and Q4. Use the [overview](../../superpowers/plans/bound-workspace-api-working-sets/plan.md) and [current architecture](../../features/bound-workspace-api-working-sets/03-architecture.md). Keep the legacy API usable during the additive writer rollout. Switch all impact-dependent API routes together after readiness checks.

### Task 10 — Derive and publish the indexed projection

**Files** — New `runtime/RuntimeKnowledge.Store/Sql/009_impact_projection.sql`, `ImpactProjectionWriter.cs` and `runtime/RuntimeKnowledge.Tests/ImpactProjectionTests.cs`. Extend `BundleReader.cs` and reuse the engine's existing validation of impact input, relationship directions and evidence.

**Interfaces** — `PrepareAsync(string manifestId, CancellationToken token)` returns an asynchronously disposable verified input and private spool with deterministic projection digest. `PublishAsync(NpgsqlTransaction tx, Guid generation, PreparedImpactProjection prepared, CancellationToken token)` inserts one format-v2 projection and readiness row. A bundle without impact input has no v2 projection.

- [ ] Test an existing valid bundle twice, one with a corrupt evidence object, one without impact input and an injected failure before readiness. Verify that a repeatable build writes identical ordered rows and digest, checks source revisions, and has no visible partial projection. Verify evidence blocks ≤ 256 KiB, windowable records, stable source/assertion ordering and independently indexed term memberships. The wide shared-term fixture must store term memberships and links rather than the cross-product of all node pairs.

  ```csharp
  Assert.Equal(first.Digest, second.Digest);
  Assert.Equal(expectedRevisions, first.SourceRevisions);
  Assert.All(first.EvidenceBlockSizes, size => Assert.InRange(size, 1, 256 * 1024));
  Assert.Equal(expectedMembershipCount, first.TermMembershipCount);
  Assert.False(await fixture.IsV2ReadyAsync(corruptManifest));
  Assert.False(await fixture.IsV2ReadyAsync(interruptedManifest));
  ```

- [ ] Run the database test launcher for `ImpactProjectionTests`. Expect the writer or readiness query to be absent.
- [ ] Add versioned rows keyed by generation and snapshot, with canonical key/ordinal fields, node/term memberships, directional assertion indexes, bindings, coverage, evidence descriptors and separately seekable evidence blocks. Process verified manifest objects incrementally, spooling private temporary data for second passes and keeping the legacy package path available. Publish the readiness row and canonical digest in the same transaction as the complete projection. Preserve exact stable tie data in the projection and compare index keys to the engine's ordinal comparator with Unicode fixtures.
- [ ] Re-run the scoped tests and verify API-role access is limited to projection reads. Ensure private spool cleanup on completion and failed validation.
- [ ] Commit `feat(impact): derive indexed snapshot projection` and push.

### Task 11 — Connect publication, repair and replay

**Files** — `runtime/RuntimeKnowledge.Store/Snapshots.cs`, `Replay.cs`, `runtime/RuntimeKnowledge.Worker/BundleImport.cs`, existing `ImpactPublicationTests.cs` and `ReplayTests.cs`.

**Interfaces** — Extend `StageAsync`, `ActivateAsync` and `RepairModelsAsync` to share Task 10's writer. Gate activation on format-v2 readiness for the same generation. Extend replay's verification report with deterministic per-format impact projection digests for activated snapshots through the requested journal position.

- [ ] Stage an old bundle with only a legacy package, run repair twice, and verify one v2 readiness row and usable legacy output. Pause preparation after reading the active generation and race it with rebuild cutover. The wrong-generation build cannot authorize activation. Check that retry repairs the current generation. Rebuild at the same journal head and compare each format's digest, then check the old API still reads the compatibility package while rollback remains open.

  ```csharp
  Assert.Equal(1, await fixture.RepairAsync());
  Assert.Equal(0, await fixture.RepairAsync());
  Assert.True(await fixture.LegacyPackageReadableAsync());
  Assert.Equal(live.V2Digests, replay.V2Digests);
  Assert.Equal(live.LegacyDigests, replay.LegacyDigests);
  Assert.False(await fixture.ActivatedFromStaleReadinessAsync());
  ```

- [ ] Run the database launcher for `ImpactPublicationTests|ReplayTests` using fully qualified filter terms. Expect the legacy-only or wrong-generation case to fail.
- [ ] Prepare verified input and perform substantial repair outside the journal-head lock. Publish or verify the pinned readiness in one short transaction. Activation checks the generation, format and snapshot after obtaining the lock and before moving the pointer. Maintain legacy compatibility for old readers in the rollback window and ensure idempotent publisher retries. Replay derives both formats for every activated snapshot included in the prefix and verifies the digests before cutover.
- [ ] Re-run the scoped tests. Run the existing publisher repair and replay smoke. Check that a candidate without impact input keeps the established unavailable contract.
- [ ] Commit `feat(impact): gate activation on projection readiness` and push.

### Task 12 — Open pinned readers with bounded windows and leases

**Files** — New `runtime/RuntimeKnowledge.Impact/Model/IImpactSnapshotReader.cs`, `runtime/RuntimeKnowledge.Store/ImpactSnapshotReader.cs`, `runtime/RuntimeKnowledge.Api/ImpactBlockCache.cs`, `runtime/RuntimeKnowledge.Tests/ImpactSnapshotReaderTests.cs`. Adapt `ImpactModel.cs` through an offline implementation of the same reader.

**Interfaces** — `OpenAsync(string? expectedSnapshot, CancellationToken token)` opens a pinned reader implementing `IAsyncDisposable`. Its immutable identity contains generation, snapshot ID and format. The reader exposes keyed metadata, support, coverage, evidence descriptors and blocks, plus ordered lead and edge windows with an exclusive after key. Return continuation and charged decoded bytes per batch. Pass a block lease provider from the API into the store reader through a store-owned interface. The shared impact engine depends only on `IImpactSnapshotReader`. The offline adapter supplies the same sequence and identity data from the verified bundle or its existing indexes. Use the engine's existing `(SourceId, NodeIri)` pair for nodes.

- [ ] Test repeatable read across activation, cancellation before and during fill, duplicate concurrent fill, failed fill retry, and attempted eviction while an old snapshot lease is held. Use a small test cache to force pressure and also verify production defaults. Assert that oversized payloads are read sequentially and each ordinary decoded window or evidence block fits its limit.

  ```csharp
  Assert.Equal(64 * 1024 * 1024, ImpactBlockCache.DefaultCapacityBytes);
  Assert.Equal(16 * 1024 * 1024, readerLimits.RequestBufferBytes);
  Assert.InRange(window.DecodedBytes, 0, 1024 * 1024);
  Assert.InRange(block.DecodedBytes, 0, 256 * 1024);
  Assert.Equal(snapshotA, inFlight.Identity.SnapshotId);
  Assert.Equal(snapshotB, fresh.Identity.SnapshotId);
  Assert.Equal("snapshotChanged", stale.Code);
  Assert.InRange(cache.LiveLeaseAndFillBytes, 0, cache.CapacityBytes);
  ```

- [ ] Run DB test launcher for `ImpactSnapshotReaderTests`. Expect absence of the pin or budget behavior.
- [ ] Resolve state and verify caller pin in one repeatable-read scope. Bind every query to that immutable identity. Use canonical exclusive keysets and pass cancellation to the database. Include leased, evicted-but-live and in-flight blocks in the byte budget. Keep uncacheable values under bounded sequential reads. Release reservations on cancel or error. Dispose the transaction when the calculation has what it needs to serialize.
- [ ] Re-run tests and assert no stale read can return a row from another projection. Verify offline fixtures with the same ordered descriptor queries.
- [ ] Commit `feat(impact): read pinned snapshot blocks within byte budgets` and push.

### Task 13 — Page lead results in the shared engine

**Files** — `runtime/RuntimeKnowledge.Impact/Engine/Candidates.cs`, reader adapters from Task 12, `runtime/RuntimeKnowledge.Tests/Impact/CandidatesTests.cs`.

**Interfaces** — `FindPageAsync(IImpactSnapshotReader reader, string query, string? exactIri, ImpactLeadSortKey? after, int pageSize, CancellationToken token)` yields ordered leads, query-wide coverage/gaps and next key. `ImpactLeadSortKey` contains the existing match rank, source, IRI and lead kind. The CLI's complete output uses the shared enumeration and the same matching rules.

- [ ] Run pinned exact-IRI, phrase and token cases, including same labels across sources, Unicode ordinal ties and a gap from a supported lead on a later page. Enumerate three pages from at least 201 matches and compare against the pinned ordered result. Give every first-page lead in the hydration case page evidence. Instrument evidence reads so only returned leads hydrate page payloads. Query-wide gaps must match on every page. Assert no absent match key appears and the final page has no next key.

  ```csharp
  Assert.Equal(pinned.Ids, pages.SelectMany(page => page.Leads).Select(LeadId));
  Assert.All(pages, page => Assert.Equal(pinned.Gaps, Canonical(page.Gaps)));
  Assert.All(pages, page => Assert.InRange(page.Leads.Count, 0, 100));
  Assert.InRange(testReader.MaxRetainedLeadKeys, 0, 101);
  Assert.Equal(pages[0].Leads.Count, firstPageFullEvidenceHydrations);
  Assert.Null(pages[^1].NextKey);
  ```

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter FullyQualifiedName~CandidatesTests`. Expect the bounded page contract to fail.
- [ ] Reuse the .NET exact/phrase/token matcher and ordinal ordering. Load compact descriptors in windows and retain only the best 101 keys strictly after the cursor. Hydrate the 100 selected leads. Reduce query-wide missing-evidence facts for supported matching leads using the publisher's verified diagnostics, including leads outside the current page. Use canonical reduction order and keep the existing no-results versus no-more-page distinction.
- [ ] Re-run the scoped tests and pinned CLI search corpus.
- [ ] Commit `perf(impact): bound lead search materialization` and push.

### Task 14 — Walk ordered edge windows and preserve diagnostics

**Files** — `runtime/RuntimeKnowledge.Impact/Engine/Paths.cs`, new `ImpactDiagnosticReducer.cs`, reader adapters, `BoundTests.cs`, `CrossingsTests.cs` and a new `WindowedTraceTests.cs` under `runtime/RuntimeKnowledge.Tests/Impact`.

**Interfaces** — `TraceAsync(IImpactSnapshotReader reader, IReadOnlyList<(string SourceId, string NodeIri)> starts, int maxDepth, CancellationToken token)` yields the same trace payload. The shared internal emitter can feed either the complete bounded trace or Task 15's citation reducer. The reducer retains exact counts and ordered gaps, spilling intermediates when the 16 MiB request working allocation is reached, with the 128 MiB per-request spill limit.

- [ ] Compare ordered IDs, full steps, diagnostics and canonical JSON with the pinned trace for 499, 500 and 501 valid paths. Include cycles, a high-degree node, assertion and crossing ties, exact and downward specialisation crossings, and missing evidence on an eligible edge outside the returned path prefix. Compare diagnostic aggregation through an induced spill, then cancel a trace mid-spill and test cleanup. Track hydrated step count and bound the reader window before depth-first recursion.

  ```csharp
  Assert.Equal(Math.Min(validPaths, 500), result.Paths.Count);
  Assert.Equal(pinned.PathIds, result.Paths.Select(PathId));
  Assert.Equal(validPaths > 500 ? 1 : 0, result.Gaps.Count(IsTruncation));
  Assert.Equal(pinned.Diagnostics, Canonical(result.Diagnostics));
  Assert.InRange(testReader.MaxWindowBytes, 0, 1024 * 1024);
  Assert.InRange(localSpill.PeakBytes, 0, 128L * 1024 * 1024);
  Assert.Empty(localSpill.RemainingFiles);
  ```

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter 'FullyQualifiedName~BoundTests|FullyQualifiedName~CrossingsTests|FullyQualifiedName~WindowedTraceTests'`. Expect eager expansion or missing window support to fail.
- [ ] Merge ordered assertion, binding and reviewed-term streams. Preserve current target-key, assertion, step type and direction order with original generation sequence as the final tie-break. Visit depth-first, apply the existing cycle rule, count the 501st valid path and stop. Reduce evidence, boundary and skipped-relationship diagnostics at the same visit and depth boundary as the old engine before the fan-out walk. Hydrate canonical steps only when used for a valid path. Keep exact counters and canonical gap keys with bounded spill merges and cleanup on cancellation, completion and repeated requests.
- [ ] Re-run scoped tests and conformance, including the pinned C4 and CLI corpus.
- [ ] Commit `perf(impact): trace ordered edges in bounded windows` and push.

### Task 15 — Freeze from selected citations and adapt views

**Files** — `runtime/RuntimeKnowledge.Impact/Engine/Assessments.cs`, `Freezing.cs`, `Views.cs`, `CommandRunner.cs`, `runtime/RuntimeKnowledge.Tests/Impact/TracesTests.cs`, `FreezingTests.cs` and `ViewsTests.cs`.

**Interfaces** — Request-scoped `ReadCitationsAsync(IImpactSnapshotReader reader, JsonObject record, CancellationToken token)` consumes Task 14's trace emitter and returns selected paths plus trace membership and freeze diagnostics. Use the same reduction for CLI and API preview/save/edit. Keep legacy `schemaVersion: 1` CLI rendering on its existing compatibility path.

- [ ] Compare the five-trace, 20-start, depth-six record with the pinned frozen JSON, digest and Markdown. Test a path cited from a later trace, a rejected path beyond the cap, and evidence not on its cited path. Confirm that missing-evidence diagnostics from a cited trace still appear. Use the existing view fixtures for mapped and unmapped C4 focus. Record the maximum retained trace payload count in the test harness.

  ```csharp
  Assert.Equal(pinnedFrozenJson, Canonical(frozen));
  Assert.Equal(pinnedMarkdown, markdown);
  Assert.Equal(pinnedDigest, digest);
  Assert.Equal(expectedCitedPathIds, reduced.Paths.Select(PathId));
  Assert.Equal(0, observedUncitedPathsRetainedAfterEachTrace);
  ```

- [ ] Run the .NET trace, freeze and view tests. Expect current behavior to keep more full paths than the request needs.
- [ ] Hash and check candidate paths against cited IDs in each trace. Keep selected paths in baseline trace order with the diagnostics and membership used by freezing. Drop uncited result objects after each trace. Reuse the resulting read once within preview/save/edit and retain journal transaction checks for writes. Adapt view reads and other model-derived pins to the same reader, so API cutover can remove the full-model dependency. Preserve the CLI entry points and output contract.
- [ ] Re-run targeted tests and `npm test` for CLI regression.
- [ ] Commit `perf(impact): retain only cited trace results` and push.

### Task 16 — Cut the API over as one release

**Files** — `runtime/RuntimeKnowledge.Api/ImpactRoutes.cs`, `AssessmentRoutes.cs`, `Program.cs`, `ImpactModelCache.cs`, publisher/deployment readiness checks and relevant `ImpactApiTests.cs`, `ImpactModelStorageTests.cs` and release verifier. Retire the API model cache only after the v2 reader serves all model-dependent routes.

**Interfaces** — Keep the existing wire shapes, access and route-specific error codes. Begin one v2 read scope per search, trace, view, preview, save, edit or successor request. Release readiness checks the v2 digest for active, staged and activated replay candidates. The previous API can read the same generation's compatibility package during rollback.

- [ ] Test old bundle after readiness repair, cold/warm result identity, valid and changed search cursors, activation during in-flight reads, stale draft save and edit, bounded-citation refusal without a new revision, and API/CLI parity. Exercise the rollout scenario with an old publisher still in flight and verify the readiness check refuses cutover until it drains and the candidate is ready. Verify a previous reader can consume the compatibility package.

  ```csharp
  Assert.Equal(pinned.Paths, Canonical(cold.Paths));
  Assert.Equal(Canonical(cold), Canonical(warm));
  Assert.Equal(409, (int)staleDraft.StatusCode);
  Assert.Equal(revisionsBefore, revisionsAfterRefusedEdit);
  Assert.Equal(expectedSnapshot, fresh.SnapshotId);
  Assert.Equal(pinned.FrozenBytes, cliAndApi.FrozenBytes);
  ```

- [ ] Run scoped API/DB and CLI parity tests. Expect bounded-reader activation and the no-legacy-read assertion to fail before cutover.
- [ ] Deploy additive SQL and a dual-format publisher first. Check backfill, drain old publisher invocations, compare live and replay digests at the same head, and enable the API only when readiness passes. Derive result metadata and cited evidence within the pinned read view. Keep existing stale checks before journal writes. Roll back API/Web pairing using compatible packages if acceptance fails. Record the later retirement as a separate migration outside this increment.
- [ ] Re-run API tests and OpenAPI parity, and exercise old/new reader rollback in the isolated deployment.
- [ ] Commit `feat(impact): serve workspace through indexed snapshot reads` and push.

### Task 17 — Qualify the full working set

**Files** — `runtime/RuntimeKnowledge.Tests/Impact/LargeModel.cs`, `ImpactPerformanceTests.cs`, `deploy/workspace/verify-working-set.mjs`, `test/workspace-working-set.test.mjs`.

**Interfaces** — `validateImpactRun(record, baseline)` verifies the Q1/Q2 matrix, correlates release/environment, snapshot and invocation IDs, and retains case-aware distributions and request outcomes. Require a named real-deployment sample for the AWS result.

- [ ] Test that matching cold/warm and turnover samples at exactly `800 * 1024 ** 2` bytes pass; an added byte, wrong fixture or reused sample ID, missing fan-out/evidence case, failed request, p95 above 2,000 or 5,000 ms, or preview above the deployment timeout fails. Do the same for a four-concurrent run and a simulated run marked as AWS evidence.
- [ ] Run `node --test test/workspace-working-set.test.mjs`. Expect incomplete qualification coverage.
- [ ] Generate deterministic 10,000/50,000 and 20,000/100,000 fixtures. At the larger size independently vary 100/1,000/10,000 eligible edges and 1/8/32 MiB evidence with cited and uncited data; include two-snapshot turnover. Run one and four concurrent requests, 100 reference queries per route, and the maximum preview. Correlate Lambda high-water reports with identified executions, preserve failed invocations, and record response bytes, spill and cache high-water. Separate reports for Q1/Q2, Q3 and Q5. Reference the contribution and database run IDs rather than re-capturing them as if they were impact measurements.
- [ ] Re-run the Node checks and scoped performance suite. Verify pending versus passing status in the record for each environment. A deployment without matching live evidence has an open qualification result.
- [ ] Commit `test(impact): qualify deployed working sets` and push. Run all increment checks. Stop after green CI and the final developer-build handoff.
