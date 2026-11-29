# Bound workspace API working sets implementation plan

> **For agentic workers:** Use `superpowers:executing-plans` for native execution or `superpowers:subagent-driven-development` if the owner chooses delegation. Use the detailed increment file below as the task checklist. Stop after each increment.

## Increments

| Increment | Behaviours delivered | Quality attributes to respect | Tasks | Detailed plan |
| --- | --- | --- | --- | --- |
| I1. Authentication and measurement baseline | Walking skeleton | Q1–Q5 | 1–2 | [Baseline](../../../detailed-implementations/bound-workspace-api-working-sets/i1-baseline.md) |
| I2. Exact semantic search | B9 | Q3, Q4 | 3–4 | [Semantic search](../../../detailed-implementations/bound-workspace-api-working-sets/i2-semantic-search.md) |
| I3. Bounded contribution reads | B8, B10, B11, B12 | Q1, Q4, Q5 | 5–9 | [Contributions](../../../detailed-implementations/bound-workspace-api-working-sets/i3-contribution-reads.md) |
| I4. Indexed impact reads and cutover | B1, B2, B3, B4, B5 | Q1, Q2, Q4 | 10–17 | [Impact](../../../detailed-implementations/bound-workspace-api-working-sets/i4-impact-reads.md) |

I1 proves the existing signed-in deployment path and records the release baseline. I2 and I3 can finish without changing the impact package. I4 keeps the publisher, snapshot pin and shared engine cutover together since search, trace, view and assessment use the same read model. Every increment leaves the workspace deployable. Intermediate migrations are additive, with readiness checked before a new read path is enabled.

**Goal** — Deliver predictable API and database working sets while preserving complete graph contributions, stable impact results and exact semantic search.

**Architecture** — PostgreSQL stores both the verified, versioned impact projection and the contribution wire-record projection. The shared .NET impact engine consumes bounded windows. The contribution API budgets the serialized envelope, and the Web client can continue a deferred collection or resume a record. Semantic search scores eligible keys before hydrating winners.

**Tech stack** — Existing Node test runner, .NET 10 SDK pinned by `runtime/global.json`, ASP.NET Core, Blazor, PostgreSQL with AGE and pgvector, and the existing API Gateway/Lambda and container deployments.

**Spec** — [Vision](../../../features/bound-workspace-api-working-sets/01-vision.md), [behaviours](../../../features/bound-workspace-api-working-sets/02-behaviours.md) and [architecture and ADRs](../../../features/bound-workspace-api-working-sets/03-architecture.md).

**Build executor** — The owner chose Codex in the existing feature worktree, one increment at a time. Use `feature/bound-workspace-api-working-sets/dev-build` after the plan PR merges.

## Global constraints

- Lock baseline release, candidate release, fixture manifests or data revisions, search profile, vectors and workload labels before comparing results. Use the same database configuration and warm-up on both sides.
- Q1 qualifies 10,000 nodes and 50,000 assertions and 20,000 nodes and 100,000 assertions against 800 MiB peak per deployed API instance. At the larger size sweep 100, 1,000 and 10,000 eligible incident edges and 1, 8 and 32 MiB of valid evidence payloads independently. Run one and four concurrent requests and include cold/warm reads, later search pages, depth-six traces, five-trace preview, Q5 cases and two-snapshot turnover.
- Q2 runs 100 reference-size requests per route for search p95 ≤ 2 s and depth-four paths p95 ≤ 5 s. The maximum preview has five traces of twenty starts at depth six and completes within the deployment timeout and 30-second reference limit. A failed request cannot count as a passing memory run.
- Preserve the 100-lead impact search page, exact lead rank and ordinal ties, query-wide gaps and the first 500 valid paths with one truncation gap only at the 501st. Keep canonical path IDs and CLI/API parity, reviewed crossing rules and frozen assessment bytes. Compare the schema-1 CLI and C4 view fixtures as regression coverage.
- Q5 budgets 5 MiB for the actual buffered Lambda response, including UTF-8 encoding, proxy escaping, headers, wrapper and cursor metadata. Each contribution collection takes at most 50 entries, permits an initial zero-entry prefix in a graph response, and can return an open reference for an oversized record. Fetch one 256 KiB part per protected record read. U11 defines the graph base-data boundary.
- Q3 uses 10,000 and 20,000 eligible vectors, one and four concurrent requests and at least 100 requests per combination. Set the numeric database memory budget in the baseline record before candidate runs, within measured baseline peak above idle and available headroom. Compare peak above idle, temporary bytes and query p95. Preserve exact cosine score, cutoff, job-ID tie-break and index-pending state.
- Keep contribution revisions and the journal authoritative. Build derived data atomically with publication or contribution writes and keep replay and rollback checks. API and Web roll out together with regenerated OpenAPI. Every stored-evidence and contribution route enforces its existing reader policy.
- Write failing tests first and stage only the task's files. Each task ends with one inspected commit and push to the build branch. Run `npm test` and `dotnet test runtime/RuntimeKnowledge.Tests --filter 'Category!=Database&Category!=Performance'` at each increment boundary. Run `bash deploy/workspace/database/test-db.sh run dotnet test runtime/RuntimeKnowledge.Tests --filter Category=Database` for database increments, and the cited scoped tests for each task. Regenerate and check `runtime/openapi/workspace-api.json` when the contract changes.
- Open or update a build review branch using the repository's PR rules and refresh the fingerprint after each push. Wait for green CI and post an increment handoff. Deployed Q1/Q2/Q3/Q5 evidence belongs in the run record and must refer to the actual environment. The harness reports local or simulated runs separately.

## Review focus

- A reused warm environment can report a previous invocation's high-water memory. Task 2 rejects mismatched release or fixture labels, and Task 17 requires identifiable cold, warm and turnover samples.
- A stale annotation with a high score can outrank an eligible hit if filtering follows the limit. Task 3 places a stale high scorer and an exact tie in the pinned result test.
- JSON inside the Lambda response body is escaped again. Task 6 measures quote-heavy and Unicode payloads with headers and cursors at the exact envelope boundary.
- A part boundary can split a UTF-8 character, and a failed fetch may be retried. Task 8 checks exact reconstruction, retry and staleness with the same open record.
- Eviction during snapshot turnover can hide an old live block from the cache allocation. Task 12 counts the lease until release, and Task 17 checks an in-flight read alongside activation.

## Tasks by increment

| Task | Files and interface | Verification and commit |
| --- | --- | --- |
| 1. Verify the existing deployment path | `deploy/workspace/verify-working-set.mjs`, `test/workspace-working-set.test.mjs`. `runSmoke(options)` yields release, health and protected-route outcomes. | Authenticated target, anonymous refusal, wrong expected release. `test(workspace): establish working-set deployment smoke`. |
| 2. Pin the qualification baselines | Same verifier and tests, `runtime/RuntimeKnowledge.Tests/Impact/LargeModel.cs`. `validateRun(record, baseline?)`; deterministic pinned manifest and query-vector digests. | Reject missing or mismatched samples, failing responses and missing Q3 budget. `test(workspace): record working-set baseline matrix`. |
| 3. Rank semantic keys in PostgreSQL | `runtime/RuntimeKnowledge.Store/Search.cs`, `runtime/RuntimeKnowledge.Tests/SearchTests.cs`. Preserve `SearchStore.SearchAsync`. | Compare current exact score, tie order, cutoff, eligibility and pending state on pinned fixtures. `perf(search): hydrate semantic hits after exact ranking`. |
| 4. Validate database qualification | Verifier and Node test. `compareSemanticRuns(baseline, candidate)`. | Match same-profile workload at both sizes and concurrency levels. Check memory, temporary bytes and p95. `test(search): qualify exact semantic query cost`. |
| 5. Project contribution descriptors and parts | `runtime/RuntimeKnowledge.Store/Sql/008_contribution_reads.sql`, `ContributionReadStore.cs`, tests. `ReadDescriptorsAsync` and `ReadPartAsync` in the caller's transaction. | Backfill, write/edit/remove and replay match the record digest. `feat(contributions): project indexed revision reads`. |
| 6. Measure the contribution response envelope | `runtime/RuntimeKnowledge.Api/ContributionResponseBudget.cs`, `LambdaHosting.cs`, tests. `Fits` delegates to the buffered-response encoder. | Exact byte boundary plus escaping, headers and cursor accounting. `feat(contributions): budget serialized response bytes`. |
| 7. Wire contribution pages to detail and traversal | Contracts, `GraphQueries.cs`, `WorkspaceRoutes.cs`, new contribution read routes, API spec and Web collection client. Collection request is kind, target and opaque cursor. | 123-entry parity, large entries, shared envelope, distinct and repeated owners and independent cursor refusal. `feat(contributions): page attachments within one response`. |
| 8. Open oversized revisions in the workspace | Contribution read routes, Web client and record viewer, API spec, tests. Record request binds owner, ID, revision and opaque position. | Resume after failure, multibyte reconstruction, auth, stale and wrong-target refusal. `feat(contributions): resume oversized record reads`. |
| 9. Qualify contribution delivery | Verifier, graph fixtures and Node tests. `validateContributionRun` records actual marshalled bytes and reconstruction parity. | Check Q5 matrix with audit metadata only. `test(contributions): qualify buffered response envelopes`. |
| 10. Build the indexed impact projection | `runtime/RuntimeKnowledge.Store/Sql/009_impact_projection.sql`, `ImpactProjectionWriter.cs`, `BundleReader.cs`, tests. `PrepareAsync` and `PublishAsync` share a deterministic digest. | Corrupt, absent and interrupted inputs, old fixture, repeated digest. `feat(impact): derive indexed snapshot projection`. |
| 11. Wire publisher repair and replay | `Snapshots.cs`, `Replay.cs`, `BundleImport.cs`, impact publication tests. Readiness pinned by generation, snapshot and format. | Legacy repair, activation race, same-prefix replay, compatibility fallback during rollout. `feat(impact): gate activation on projection readiness`. |
| 12. Pin API snapshot reads and budgets | `ImpactSnapshotReader.cs`, `ImpactBlockCache.cs`, shared snapshot interface, tests. Open one pinned reader per request. | Cache leases, cancellation and concurrent fills, 64/16/1 MiB and 256 KiB accounting. `feat(impact): read pinned snapshot blocks within byte budgets`. |
| 13. Page impact leads in the shared engine | `Candidates.cs`, new reader adapters and tests. `FindPageAsync` takes validated cursor key and reads at most 101 candidate keys. | Exact rank and ordinal ties, no evidence hydration for discarded leads, query-wide gap parity. `perf(impact): bound lead search materialization`. |
| 14. Walk ordered edge windows | `Paths.cs`, diagnostic reducer and tests. `TraceAsync` yields bounded result with the same canonical path steps. | 499/500/501, cycles, ties, reviewed crossings, missing evidence and spill cleanup. `perf(impact): trace ordered edges in bounded windows`. |
| 15. Reduce assessment traces and adapt views | `Assessments.cs`, `Freezing.cs`, `Views.cs`, `CommandRunner.cs`, tests. Freeze from request-scoped cited paths and required gaps. | Five-trace parity, rejected citations, immutable saved records, C4 and schema-1 CLI baseline. `perf(impact): retain only cited trace results`. |
| 16. Cut impact requests over as a unit | `ImpactRoutes.cs`, `AssessmentRoutes.cs`, API DI, publisher/deployment readiness and integration tests. Activate indexed reads after verified readiness. | Before/after turnover, legacy bundles, CLI/API parity and old API rollback. `feat(impact): serve workspace through indexed snapshot reads`. |
| 17. Qualify the whole working set | Impact fixtures, verifier and tests. `validateImpactRun` combines fixture results and Q1/Q2 evidence. | Reference p95, 2× growth, cold/warm memory, cancellation, deployed timeout and release evidence. `test(impact): qualify deployed working sets`. |
