---
feature: 244
slug: bound-workspace-api-working-sets
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Workspace working-set acceptance

Local acceptance used the Mac's disposable workspace and pinned synthetic fixtures. Record the operator's confirmation and review the plain-language test scope before running the executable checks. James Mitchell deferred AWS acceptance on 30 November 2026. The deployed walkthroughs, executable checks, Q1–Q5 measurements and previous-reader rollback rehearsal are tracked in [#269](https://github.com/jamiemitchellconsultants/division-ontology/issues/269).

## Walkthroughs and executable checks

| ID | Walkthrough and expected result | Tests |
| --- | --- | --- |
| B1 | 1. Activate the existing synthetic bundle and start a fresh API instance. Expect the active snapshot to match the pinned manifest. 2. As a reader, search for `ecommerce` and trace supported leads, then repeat both requests. Expect non-empty results and identical ordered search and trace responses on the same source revisions. | [Local walkthrough](#first-local-walkthrough)<br>[Cold and warm reads][cold-warm]<br>[Legacy repair and replay][legacy-replay] |
| B2 | 1. Leave a cursor and draft on snapshot A and start a read while activating B. Expect the in-flight read to use A throughout or return `snapshotChanged`. 2. Reuse A's cursor and draft after B activates. Expect 409 with no result. Start a fresh read and expect only B's revisions. | [Pinned reader][pinned-reader]<br>[Stale reads][stale-reads]<br>[Stale drafts][stale-drafts] |
| B3 | 1. Run phrase and token queries against the paging fixture and follow each continuation. Expect all ordered leads once, at most 100 per page, page evidence and pinned provenance, and the same search-wide gaps on each page. 2. Run the exact IRI query and compare it with the baseline. Move a cursor to another query or damage it and expect 422. | [Lead parity][lead-parity]<br>[Lead paging][lead-paging]<br>[Mismatched cursor][mismatched-cursor] |
| B4 | 1. Trace the 499, 500 and 501-path cases in the workspace and CLI. Expect the baseline order, path IDs, steps and evidence, with one truncation gap only in the 501-path case. 2. Check the crossing, cycle and unavailable-evidence cases. Expect the baseline diagnostics and crossing decisions. | [Trace order][trace-order]<br>[Path limits][path-limits]<br>[CLI parity][cli-parity]<br>[API performance][api-performance] |
| B5 | 1. Preview the five-trace, twenty-start, depth-six draft and compare content, digest and Markdown with the baseline. Expect revision history to be unchanged. 2. Save and edit the valid draft as manager. Expect only those writes to create revisions. 3. Try a path outside the first 500 and evidence outside the cited paths. Expect refusal and no revision. | [Maximum preview][maximum-preview]<br>[Assessment API][assessment-api]<br>[Path limits][path-limits] |
| B8 | 1. Open a paged collection and try its cursor against a different target and kind. Expect 422 with no partial page. 2. Update a contribution or activate another snapshot and retry the original cursor. Expect 409 and a prompt to restart. Try the cursor as an anonymous caller and as a signed-in caller without read access. Expect 401 and 403 respectively. | [Collection paging][collection-paging]<br>[Record reads][record-reads]<br>[Traversal verifier][traversal-verifier] |
| B9 | 1. Run pinned searches at limits 1 and 100. Expect ordered hits, scores, text, provenance and index status to match the baseline. 2. Repeat near the cutoff, on a tie, with a stale revision and with no match. Expect only current eligible hits at or above the cutoff. | [Exact ranking][exact-ranking]<br>[Deployed request parity][request-parity] |
| B10 | 1. Follow annotation and codification pages for the two 123-entry small collections. Expect 50, 50 and 23 entries in ascending ID order with no repeats. 2. Repeat on 128 KiB annotations. Expect shorter pages that still advance. Open an empty collection and finish a populated one. Expect no continuation in either terminal case. | [Annotation paging][annotation-paging]<br>[Codification paging][codification-paging] |
| B11 | 1. Run the graph fixture with repeated and distinct owners. Expect unchanged path order and graph continuation, one collection per owner, and an owner with zero entries and a start cursor. 2. Follow that owner's collection. Expect the same ID order as detail while the graph cursor stays at its original position. | [Shared budget][shared-budget]<br>[Traversal verifier][traversal-verifier] |
| B12 | 1. Open an oversized record, interrupt a part read and resume. Expect the next unread part and the original byte length, digest, revision and provenance. 2. Try the token on a different revision, then activate a new snapshot and retry the original. Expect 422 for the wrong revision and 409 for the stale view, with no mixed record. | [Resumable reads][resumable-reads]<br>[Record view][record-view] |

[cold-warm]: ../../../runtime/RuntimeKnowledge.Tests/ImpactApiTests.cs#L31
[legacy-replay]: ../../../runtime/RuntimeKnowledge.Tests/ImpactPublicationTests.cs#L110
[pinned-reader]: ../../../runtime/RuntimeKnowledge.Tests/ImpactSnapshotReaderTests.cs
[stale-reads]: ../../../runtime/RuntimeKnowledge.Tests/ImpactApiTests.cs#L123
[stale-drafts]: ../../../runtime/RuntimeKnowledge.Tests/AssessmentApiTests.cs#L146
[lead-parity]: ../../../runtime/RuntimeKnowledge.Tests/Impact/CandidatesTests.cs
[lead-paging]: ../../../runtime/RuntimeKnowledge.Tests/ImpactApiTests.cs#L71
[mismatched-cursor]: ../../../runtime/RuntimeKnowledge.Tests/ImpactApiTests.cs#L93
[trace-order]: ../../../runtime/RuntimeKnowledge.Tests/Impact/WindowedTraceTests.cs
[path-limits]: ../../../runtime/RuntimeKnowledge.Tests/Impact/BoundTests.cs
[cli-parity]: ../../../runtime/RuntimeKnowledge.Tests/Impact/ConformanceTests.cs
[api-performance]: ../../../runtime/RuntimeKnowledge.Tests/ImpactPerformanceTests.cs
[maximum-preview]: ../../../runtime/RuntimeKnowledge.Tests/ImpactPerformanceTests.cs#L83
[assessment-api]: ../../../runtime/RuntimeKnowledge.Tests/AssessmentApiTests.cs
[collection-paging]: ../../../runtime/RuntimeKnowledge.Tests/ContributionPagingTests.cs
[record-reads]: ../../../runtime/RuntimeKnowledge.Tests/ContributionRecordReadTests.cs
[traversal-verifier]: ../../../deploy/workspace/verify-traversal-paging.mjs
[exact-ranking]: ../../../runtime/RuntimeKnowledge.Tests/SearchTests.cs#L25
[request-parity]: ../../../deploy/workspace/verify-working-set.mjs
[annotation-paging]: ../../../runtime/RuntimeKnowledge.Tests/ContributionPagingTests.cs#L25
[codification-paging]: ../../../runtime/RuntimeKnowledge.Tests/ContributionPagingTests.cs#L54
[shared-budget]: ../../../runtime/RuntimeKnowledge.Tests/ContributionPagingTests.cs#L107
[resumable-reads]: ../../../runtime/RuntimeKnowledge.Tests/ContributionRecordReadTests.cs#L22
[record-view]: ../../../runtime/RuntimeKnowledge.Tests/ContributionRecordViewTests.cs

## Quality checks

| ID | Check and expected result |
| --- | --- |
| Q1 | Run pinned 10,000-node/50,000-assertion and 20,000-node/100,000-assertion fixtures. Sweep fan-out at 100, 1,000 and 10,000 edges and evidence at 1, 8 and 32 MiB independently. Include cold and warm reads, later pages, depth-six traces, preview, contributions and snapshot turnover at one and four concurrent requests. Record any failure. Expect each deployed Lambda instance to stay at or below 800 MiB. Use `ImpactPerformanceTests` locally and `qualify-impact` with deployed captures. |
| Q2 | At the reference size, run 100 searches and 100 depth-four traces per route and the maximum five-trace preview. Expect p95 at or below 2 s and 5 s respectively, and preview within 30 s and within the deployment timeout. Expect no Q1 out-of-memory failures. |
| Q3 | Compare the same measured 10,000 and 20,000-vector workloads at one and four concurrent requests, with at least 100 requests per condition. Expect candidate memory at or below the published baseline budget and candidate p95 and temporary I/O at or below baseline. Run the local search and verifier checks, then validate captured deployed records with `compare-semantic`. |
| Q4 | Compare pinned result and evidence fields, including full provenance. Exercise anonymous and signed-in callers without workspace read access and expect 401 and 403 with no protected content. Use the API tests locally and repeat the identity and parity checks on the deployed fixtures. |
| Q5 | Measure actual marshalled Lambda envelopes for small detail, wide annotations, shared traversal and interrupted oversized record cases at both concurrency levels. Expect every envelope to fit in 5 MiB and complete records to match their pinned digest. Use `ContributionResponseBudgetTests` and the contribution API tests for the local simulation. Use `qualify-contributions` on deployed captures. |

## First local walkthrough

Use the local walkthrough command in the [runbook](05-runbook.md#deploy) with `check=B1`. The runner restarts the demo API before each cold request and writes response digests. It prints failures only. Review the executable B1 test separately after confirming the walkthrough.

## Second local walkthrough

Use the same demo and reader settings with `verify-working-set-walkthrough.mjs B2`. The runner stages the synthetic paging fixture, opens a search cursor and draft, and switches back to the original snapshot alongside an impact read. It checks the response against the older snapshot or a 409 conflict. It then checks that the earlier cursor and draft receive 409 and that fresh search uses the restored source revisions. It prints failures only and records the two snapshot IDs and request outcomes in `b2-walkthrough.json`.

## Third local walkthrough

Use the same demo and reader settings with `verify-working-set-walkthrough.mjs B3`. The runner compares all 250 leads and their source revisions with the pinned corpus, checks token and exact IRI matches, and expects 422 for malformed and mismatched cursors. It then checks verified page evidence and a later lead's unavailable-text gap on every search page. It restores the original synthetic snapshot, prints failures only and records the outcomes in `b3-walkthrough.json`.

## Fourth local walkthrough

Use the same demo and reader settings with `verify-working-set-walkthrough.mjs B4`. The runner uses the same bundles for the signed-in API and local CLI. It compares their shared path IDs, step order, evidence and diagnostics, and checks the retained prefix for 499, 500 and 501 eligible paths. It also checks cycle handling, missing evidence and the directions allowed by reviewed crossings. The API exposes an extra excerpt field on evidence records. The comparison keeps the excerpts shared under the page details. The runner restores the original synthetic snapshot, prints failures only and records the outcomes in `b4-walkthrough.json`.

## Fifth local walkthrough

Use the same demo with its reader and manager settings and run `verify-working-set-walkthrough.mjs B5`. The runner builds a draft with five depth-six traces and twenty starts per trace. It compares preview Markdown and the frozen digest with the CLI and checks that preview leaves the saved list and revision history unchanged. It creates and edits one synthetic assessment, then verifies that an out-of-limit path and evidence outside the cited paths each cause refusal without a new record or revision. It restores the original snapshot, leaves the synthetic assessment in the disposable workspace and writes `b5-walkthrough.json`. It prints failures only.

## Grouped local acceptance

On the Mac, use `bash deploy/workspace/verify-working-set-local.sh walkthrough NEW_EVIDENCE_DIRECTORY` to exercise B8–B12 together using the existing synthetic PostgreSQL scenario drivers. The API scenarios use fixture identities and the same route handlers as the workspace. The pinned semantic scenario supplies fixture vectors directly to the local search store. Review the outcomes together and record the operator's confirmation.

After that review, one approval covers `bash deploy/workspace/verify-working-set-local.sh executable NEW_EVIDENCE_DIRECTORY`. This batch creates a fresh disposable database, runs the selected tests and prints only failures. Keep the reports from the walkthrough and executable runs in separate directories.

| Scope | Executable checks for approval |
| --- | --- |
| B5 | Test the five-trace preview, compare frozen content and Markdown, check valid save and edit, and refuse a path beyond the trace limit or evidence outside the cited paths. Verify preview creates no saved assessment. |
| B8, B10–B12 | Test cursor ownership, authorization and staleness, stable pages for small and wide collections, codifications tied to current revisions, independent graph continuations, and interrupted record reads that reconstruct the same revision and digest. Verify that altered inline parts are refused. |
| B9 | Test exact ranking at limits 1 and 100 against pinned scores and provenance, including ties, cutoff, stale annotations and no matches. Check that the search index follows current revisions. |
| Q1–Q5, local | Run signed-in reference and doubled fixtures, fan-out and evidence sweeps, snapshot turnover and reference timing checks. Exercise local access checks, verifier comparisons and simulated Lambda envelopes at the 5 MiB boundary. Deployed measurements use their own run records. |

## Results

| ID | Local results | AWS status |
| --- | --- | --- |
| B1 | Walkthrough passed on 30 November 2026 by James Mitchell. Both approved executable checks passed. | Deferred |
| B2 | Walkthrough passed on 30 November 2026 by James Mitchell. All three approved executable checks passed. | Deferred |
| B3 | Walkthrough passed on 30 November 2026 by James Mitchell. All five approved executable checks passed. | Deferred |
| B4 | Walkthrough passed on 30 November 2026 by James Mitchell. All six approved executable checks passed. | Deferred |
| B5 | James Mitchell confirmed the walkthrough. The approved executable checks passed on 30 November 2026. | Deferred |
| B8–B12 | James Mitchell confirmed seven automated walkthrough passes. The approved executable checks passed on 30 November 2026. | Deferred |
| Q1–Q5 | Local quality checks passed on 30 November 2026. See the measurements and scope below. | Deferred |

For each result, record the date, operator, release, fixture and evidence reference. Record the kind of check for each quality attribute. Keep deployed measurements and local simulations distinct.

### B1 local walkthrough evidence

James Mitchell confirmed the walkthrough on the disposable Mac workspace at `http://workspace.localhost:18088`. The runner completed at 12:32 UTC on 30 November 2026 using merged build `a114f70738f74a6c5f890f84389f6235131d360e`.

| Evidence | SHA-256 |
| --- | --- |
| Active synthetic snapshot | `cbe90bbb055571e3730185f84383ad5335334b8b298eee3350e2c272612e33db` |
| Matching cold and warm search responses | `d6f9189595cad8cd4cb2e9452c2914c364579ffe279548118c05fcac4adf75c9` |
| Matching cold and warm trace responses | `56d1704a3a02d1e612d7715037fb32ee6f9f5c1b22876e8f22159598b4920ed5` |
| Approved executable test report, `b1-executable.trx` | `019d236c210075560b392e3e20e0284d13506d99bdc97f4b1309c9e2800e12bf` |

James Mitchell approved the executable checks. Codex ran them on disposable PostgreSQL at 12:37 UTC on 30 November 2026 against the same merged build. The report records two passes, zero failures and zero skips.

### B2 local walkthrough evidence

James Mitchell confirmed the walkthrough on the same local build at 12:41 UTC on 30 November 2026. The read submitted during the switch returned 200 with the earlier snapshot's result. The earlier cursor and draft then returned 409 `snapshotChanged`, and a fresh search matched the restored snapshot and its source revisions. The runner recorded these outcomes in `b2-walkthrough.json`.

| Fixture | Snapshot |
| --- | --- |
| Earlier paging snapshot | `d9d1ce942fd94a9a4b0199f47be5e081db95dde2a08952e26d8ef50f752d59ad` |
| Restored active snapshot | `cbe90bbb055571e3730185f84383ad5335334b8b298eee3350e2c272612e33db` |

James Mitchell approved the executable checks. Codex ran them on disposable PostgreSQL at 12:43 UTC on 30 November 2026 against the same merged build. The `b2-executable.trx` report records three passes, zero failures and zero skips. Its SHA-256 is `d983580f5dad63195600b98a7cc71d30b79e532c2e44feabb1806cbd3fd2cd8a`.

### B3 local walkthrough evidence

James Mitchell confirmed the walkthrough on the same local build at 12:47 UTC on 30 November 2026. The three pages contained 100, 100 and 50 leads and matched the pinned corpus in order and source revision. Token and exact IRI searches matched, malformed and mismatched cursors returned 422, and the later lead's evidence gap appeared on every page.

| Evidence | SHA-256 |
| --- | --- |
| Paging snapshot | `d9d1ce942fd94a9a4b0199f47be5e081db95dde2a08952e26d8ef50f752d59ad` |
| Page-evidence snapshot | `c5524e53ff7b0d102a8eb8bf82330ac038cf74ad46120ac15f9c9cc9b2e88f1d` |
| Walkthrough report, `b3-walkthrough.json` | `9216aaac3262eb7ebc3872caeaae0635b2b9cba5549bc08e3bff01d2b7bb2882` |

James Mitchell approved the executable checks. Codex ran them on the Mac and disposable PostgreSQL at 12:49 UTC on 30 November 2026 against the same merged build. The `b3-executable.trx` report records five passes, zero failures and zero skips. Its SHA-256 is `9b07fd7b68a4c2ec82a89833a16fa99c428e4b48a8f97cd4efd2701080a76e7d`.

### B4 local walkthrough evidence

James Mitchell confirmed the walkthrough on the same local build at 12:55 UTC on 30 November 2026. The API and CLI matched on path IDs, steps, shared evidence and diagnostics. The boundary cases returned 499, 500 and 500 paths from 499, 500 and 501 eligible paths. The last case alone reported truncation. Cycles and unavailable evidence produced the expected results, exact reviewed links crossed in both directions, and specialization crossed only forward.

The `b4-walkthrough.json` report records the boundary, reviewed-link and specialization snapshots. Its SHA-256 is `d3fc92e701c1cb85784a24d73f15d738ae0bb75a76968702482436c7dc7f8067`.

James Mitchell approved the executable checks. Codex ran them on the Mac and disposable PostgreSQL at 12:56 UTC on 30 November 2026 against the same merged build. The `b4-executable.trx` report records six passes, zero failures and zero skips. Its SHA-256 is `ae1a12b94573863493934424efcf8d2f4a2608a319109b8dd77f84b2e6b3b779`.

### B5 local walkthrough evidence

James Mitchell confirmed the walkthrough on the same local build at 13:00 UTC on 30 November 2026. The five depth-six traces used twenty starts each. Preview and the CLI agreed on the frozen digest and Markdown. The valid save and edit produced revisions 1 and 2. Six attempts with a path beyond the limit or an unrelated evidence reference were refused without changing the saved revision history.

The `b5-walkthrough.json` report records the snapshot and frozen digests. Its SHA-256 is `1d9e89b80d7f01c4f7edbc7152caa41cd625c3d5823c8582ba4c0bbf54a6df7b`.

### B8–B12 grouped local walkthrough evidence

Codex ran the grouped walkthrough on the Mac using disposable PostgreSQL and merged build `a114f70738f74a6c5f890f84389f6235131d360e`. It completed at 13:12 UTC on 30 November 2026 with seven fixture passes. James Mitchell confirmed the results and approved the grouped executable checks on 30 November 2026.

| ID | Observed result |
| --- | --- |
| B8 | Collection continuation refused the wrong owner, stale views and callers without read access. |
| B9 | Searches at limits 1 and 100 matched pinned results, including scores, order, provenance and indexing status. |
| B10 | Annotation and codification pages recovered every expected ID in order. Wide records split pages before 50 entries. |
| B11 | A deferred owner could resume its collection independently while graph paging retained its position. |
| B12 | A retried part preserved its position. The complete record matched the original bytes, revision and provenance, and stale tokens were refused. |

The grouped walkthrough `runtime.trx` report has SHA-256 `aa4346ad30539e489478199bb49c3884951d1aeef7e68e0fd1744512989f0496`.

### Grouped local executable evidence

James Mitchell approved the grouped checks. Codex ran them on the Mac with a fresh disposable PostgreSQL database against merged build `a114f70738f74a6c5f890f84389f6235131d360e`. The runtime run finished at 13:22 UTC on 30 November 2026. All 47 .NET cases and 55 Node verifier cases passed with zero failures or skips.

| ID | Observed local evidence |
| --- | --- |
| B5 | The five-trace preview passed, frozen content and Markdown matched, valid saves and edits preserved revision history, and out-of-scope path and evidence citations were refused. |
| B8–B12 | The approved semantic, collection, codification, traversal, authorization, integrity and record recovery scenarios passed. |
| Q1 | The reference and doubled fixtures, independent fan-out and evidence sweeps, and snapshot turnover passed. During the 32 MiB evidence sweep the shared block cache used 8 MiB. A managed-memory sample of the local test host, which also runs the fixture, was 1,838,310,744 bytes. The 800 MiB Lambda memory limit remains to be measured on AWS. |
| Q2 | Across the one- and four-request runs, the highest reference search p95 was 872 ms and the highest depth-four trace p95 was 123 ms, rounded up. The five-trace preview finished within 6.130 s. |
| Q3 | Pinned local semantic ranking and the qualification verifier passed. Deployed PostgreSQL memory, temporary I/O and p95 comparisons are pending. |
| Q4 | Pinned parity and local authorization scenarios passed. |
| Q5 | The largest of seven locally simulated Lambda envelopes was 5,165,867 bytes. The oversized record reconstructed 5,505,584 bytes across 22 reads. The deployed Lambda envelope capture is pending. |

| Report | SHA-256 |
| --- | --- |
| Grouped runtime report, `runtime.trx` | `70a46654da9bca4d0db7e691aa2d5be1ded4eb80718ef1d4db17be9c7c7e97bc` |
| Node verifier log, `qualification-verifiers.log` | `f1a636219c33ec36e15f84debed1c5f4f0493b5474d99ab4e489f9acd8e3946b` |
