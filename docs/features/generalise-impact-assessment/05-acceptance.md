---
feature: 198
slug: generalise-impact-assessment
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Impact assessment acceptance

Use this with the [runbook](05-runbook.md) and the [accepted behaviours](02-behaviours.md). B4 was retired and B37 replaces it. The numbered steps specify what the automated walkthrough checks. Use synthetic accounts and bundles for write, restart, replay and snapshot-switch scenarios.

## Fixtures

| Fixture | What to use |
| --- | --- |
| **Order Fulfilment** | The default local and home-lab fixture with Ecommerce, Warehouse and Accounting. Search `ecommerce` for a supported start with paths. Use one manager and one separate reader. |
| **Confluence** | The synthetic policies and operations sources. Search `expense` and `approval` for evidenced nodes, `Expense archive` for the unsupported `orphan` node and `injected` for a page with hostile-looking text. The checked-in bundle, CLI arguments and expected results are in the [impact corpus](../../../test/impact-corpus/README.md). |
| **Meaning** | The claims and ledger bundle from the corpus. It has a pinned master list and a reviewed `exact` crossing. Its `paths` step 004 uses the variant with the claims link removed. The .NET direction and crossing tests provide the additional reverse, `both`, `none` and `specializes` cases. |
| **Pilot, walkthrough and paging** | The corpus supplies pinned C4 commands and expected outputs for the old pilot and its design records. The paging corpus supplies 250 leads. |
| **Large and focused fixtures** | `LargeModel` supplies 10,000 graph nodes and 50,000 assertions. The focused .NET fixtures supply unavailable evidence, 51 or more saved records, atomic write failure and a second snapshot. Use a disposable test store for fault injection. |

## Local checks for review

The local acceptance run uses the Mac workspace at `http://workspace.localhost:18087`. It starts a disposable workspace and signs in with generated fixture accounts. Review what the run checks here and in the behaviour and quality tables below.

- **Search and trace.** Search for Ecommerce, select a supported lead by keyboard, and open the steps of a traced path. Fixture tests check which evidence supports leads, when relationships can be followed or crossed, and when the trace reports a gap or stops at 500 paths.
- **Draft and save.** A reader confirms a lead, adds an unresolved gap, previews the draft and can download exactly that Markdown. The API refuses the reader's save. A manager saves the same kind of draft and another reader gets the complete saved content. The manager adds a gap as a revision, and history keeps the original content, editor and time.
- **Evidence and pins.** Fixture tests check Confluence titles, addresses and cited lines, missing metadata, ordinary document and code excerpts, and gaps from the snapshot and trace. They check that exports use the pinned inputs, match the CLI bytes and keep cited page text out of the public catalog and unauthenticated responses.
- **Recovery and access.** The browser run checks keyboard use and accessibility, then reads the same saved assessment after a restart and a replay. Focused tests change the snapshot, check that old drafts are discarded and saved content remains readable, check role boundaries, and measure search and trace performance.
- **C4 compatibility.** Search, paths, views and assessment exports run from clean pinned checkouts. The outputs are compared with the recorded C4 baseline and its allowed changes.

## Behaviour walkthroughs and executable checks

The named `*Tests` classes are in [`RuntimeKnowledge.Tests`](../../../runtime/RuntimeKnowledge.Tests). The Node tests and fixture commands are in [`test`](../../../test). `Browser` refers to the shared [impact browser verifier](../../../deploy/workspace/verify-impact-browser.mjs), run by the local and home-lab acceptance launchers. The standard home-lab launch checks the Order Fulfilment paths. Use the fixture listed for each additional scenario to reproduce its given conditions. A suite running on the Mac does not establish a deployed result.

| Id | Walkthrough and expected results | Executable checks |
| --- | --- | --- |
| B1 | 1. Search `expense` and `approval` in Confluence. Expect `supported: true`, source id, node IRI, pinned commit, match and `selected-document` reason. 2. Inspect the approval node reached by the expense assertion. Expect support from the assertion alone. With several roles, expect each role once, in order. | `SupportTests`<br>`ImpactUiTests`<br>`impact-corpus.test.mjs`<br>Confluence search |
| B2 | 1. Search `Expense archive` in Confluence. Expect the `orphan` node to appear unsupported with `No verified evidence or supported mapping`. 2. Search for a catalog-only match. Expect an unsupported lead. | `SupportTests`<br>`CandidatesTests` |
| B3 | 1. Trace from the Confluence expense node. Expect paths and no `unsupported-start` for it. 2. Submit the unsupported orphan to the CLI. Expect no paths from it and `unsupported-start` with `Start lacks verified evidence or a supported mapping`. | `StartsTests`<br>Confluence corpus<br>Steps 002 and 003 |
| B5 | 1. Request a context view for the unmapped expense node. Expect `no-c4-mapping` identifying that node. 2. Trace from the same node and render an assessment. Expect both to succeed. 3. Request a view at the wrong level for a mapped node. Expect `unsupported-focus`. | `ViewsTests`<br>Confluence corpus<br>Steps 002 and 005–007 |
| B6 | 1. Trace from both ends of each directed assertion in Meaning. Expect traversal only in the listed direction and the original assertion, evidence and direction in each step. 2. Trace the `both` case from each end. Expect a step both ways. | `DirectionsTests`<br>`ImpactUiTests`<br>`impact-meaning.test.mjs` |
| B7 | 1. Trace to an assertion whose list entry is `none`. Expect no step and no gap for it. 2. Inspect `notFollowed`. Expect the relationship and its skipped assertion count. | `DirectionsTests`<br>`ImpactUiTests`<br>`impact-meaning.test.mjs` |
| B8 | 1. Trace to an unlisted relationship from either end. Expect no step and exactly one `unlisted-relationship` gap per IRI. 2. Inspect the gap. Expect the nodes, skipped count and a reason that impact is unknown. | `DirectionsTests`<br>`ImpactUiTests`<br>`impact-meaning.test.mjs` |
| B9 | 1. Trace with Order Fulfilment or Confluence, which have no list. Expect subject-to-object traversal and one `no-relationship-master-list` gap. 2. Read its reason. Expect it to say direction is assumed. | `PathsTests`<br>`impact-master-list.test.mjs`<br>Confluence corpus |
| B10 | 1. Trace and render with Meaning. Expect the same pinned list commit and SHA-256 in the results and assessment. 2. Repeat without a list. Expect the explicit absent identity. | `DirectionsTests`<br>`impact-meaning.test.mjs`<br>`impact-master-list.test.mjs`<br>`FreezingTests` |
| B11 | 1. Trace from each side of the reviewed `exact` crossing. Expect a one-step crossing in each direction. 2. Check the step. Expect both links, their kinds, terms and catalog commit. | `CrossingsTests`<br>`ImpactUiTests`<br>`impact-meaning.test.mjs` |
| B12 | 1. Trace from an `exact` term toward a `specializes` term. Expect the crossing with both links. 2. Trace from the specialisation. Expect no return crossing and a `specialization-boundary` naming the local and shared terms. | `CrossingsTests` |
| B13 | 1. Run the Meaning variant without the claims link. Expect same-label nodes to remain separate. 2. Inspect the gaps when two nodes denote the same unlinked term. Expect one `unlinked-term` for the source and term, sorted node identities and no such gap for a node with no denoted term. | `CrossingsTests`<br>`impact-meaning.test.mjs` |
| B14 | 1. Follow an Order Fulfilment path that crosses sources through a C4 binding. Expect distinct assertion and binding steps. 2. Inspect the binding. Expect its registry commit and identity evidence. | `PathsTests`<br>`ImpactUiTests`<br>pilot corpus paths |
| B15 | 1. Sign in as reader and search a description in **Impact assessment**. Expect the active snapshot and leads with reasons. 2. In the paging fixture, follow **Load more**. Expect at most 100 per page, a cursor at each continuation and none after the last page. | `Browser`<br>`ImpactApiTests`<br>`ImpactUiTests`<br>paging corpus |
| B16 | 1. Select supported leads and trace. Expect steps in order, with endpoints, directions, assertion or crossing and evidence. 2. Inspect a two-step path. Expect an intermediate node and the relevant gaps. | `Browser`<br>`ImpactApiTests`<br>`ImpactUiTests` |
| B17 | 1. As reader, confirm one traced lead and reject another. Expect rejection to require a reason. 2. Choose a node, its path and only evidence on that path, give the impact a reason, and add an unresolved gap. Preview and download. Expect all entries in the preview and no saved record. An unrelated path or evidence fails validation. | `AssessmentApiTests`<br>`AssessmentUiTests`<br>`TracesTests`<br>`Browser` |
| B18 | 1. Save a valid draft as manager. Expect a stable link, author, time and pins. 2. Simulate an interrupted save in the disposable store. Expect neither an assessment nor a partial journal write. | `Browser`<br>`AssessmentApiTests`<br>`AssessmentStoreTests` |
| B19 | 1. Preview a draft as reader. Expect the download to work and no **Save** control. 2. Submit a save request with the reader session. Expect 403 and an intact preview and draft. | `Browser`<br>`AssessmentApiTests`<br>`AssessmentUiTests` |
| B20 | 1. Copy a newly saved link into a separate reader session. Expect the same request, leads, paths, reasons, evidence, gaps and Markdown as the saved preview. 2. Download it as the reader. Expect the saved bytes. | `Browser`<br>`AssessmentApiTests` |
| B21 | 1. List saved assessments with at least 51 records in the fixture. Expect request id, author, time and snapshot, newest first. 2. Follow the cursor. Expect no duplicates and no more than 50 per page. | `Browser` (listing)<br>`AssessmentListTests` (pagination)<br>`AssessmentUiTests` (pagination) |
| B22 | 1. As manager, edit a record pinned to the active snapshot and add a reasoned gap. Expect the change to be validated and saved as a new version. 2. As reader, open its history. Expect both versions with editor and time, and the original content on the first version. | `Browser`<br>`AssessmentApiTests`<br>`AssessmentStoreTests`<br>`AssessmentUiTests` |
| B23 | 1. Export a record from the workspace. Use that same record and its pins in `assessment-render`. 2. Compare the resulting files byte for byte. Expect equality. | `AssessmentIdentityTests`<br>Confluence corpus<br>Step 007 |
| B24 | 1. From clean, pinned C4 checkouts, run `search`, `paths` and `view`. Expect the normal output files. 2. Run `assessment-init` and `assessment-render` against the same revisions. Expect a valid record and Markdown without a workspace connection. | `impact-corpus.test.mjs`<br>`npm run acceptance:c4` |
| B25 | 1. Read an Expense policy citation from a lead, path or assessment. Expect **Expense policy**, its `/pages/1001` Confluence address, and the two lines at `pages/expense-policy.md:6-7`. 2. Compare each cited range to the pinned export. Expect exact text. | `EvidenceTextTests`<br>`ImpactUiTests`<br>Confluence corpus |
| B26 | 1. Open an approval citation whose page has incomplete metadata. Expect the file, cited lines and `page-metadata-missing`. 2. Repeat the cases with title missing, address missing and both missing. Expect one page gap for each case. | `EvidenceTextTests`<br>Confluence corpus |
| B27 | 1. Show evidence from the unavailable-text fixture. Expect path, line range, role and pinned commit with `evidence-text-unavailable`. 2. Inspect the excerpt. Expect no replacement lines from another revision. | `EvidenceTextTests`<br>`ImpactUiTests`<br>`FreezingTests` |
| B28 | 1. Open a code citation on a workspace path. Expect path, line range, commit, role and the cited lines. 2. Export the record. Expect the reference without the lines in Markdown. | `ImpactApiTests`<br>`ImpactPublicationTests`<br>`TracesTests` |
| B29 | 1. Build the public catalog from Confluence. Search its files for the exact cited page lines. Expect zero matches. 2. Request impact and assessment evidence without a session, then as a reader. Expect sign-in to be required for the cited text. | `impact-publication.test.mjs`<br>`ImpactPublicationTests`<br>`ImpactApiTests`<br>`AssessmentApiTests` |
| B30 | 1. Preview, save, reopen and export a record with snapshot coverage, lead evidence and trace gaps plus an unresolved question. Expect each gap with a reason. 2. Cite a trace without confirming its lead. Expect trace-wide gaps to remain. | `FreezingTests`<br>`TracesTests`<br>`AssessmentApiTests` |
| B31 | 1. Open a draft and a saved assessment. Expect no approval or sign-off control. 2. Add a sign-off field to an otherwise valid request or CLI record. Expect the assessment to be refused. | `Browser`<br>`AssessmentUiTests`<br>`AssessmentApiTests`<br>`FreezingTests`<br>`AssessmentsV1Tests` |
| B32 | 1. Save and reopen a record with a master list and C4 registry. Expect catalog and source commits, list commit and digest, registry commit and digests. 2. Export it. Expect the same identities. | `AssessmentApiTests`<br>`AssessmentUiTests`<br>`FreezingTests`<br>`impact-meaning.test.mjs` |
| B33 | 1. Activate a different synthetic snapshot. Try to edit a record saved on the first one. Expect the snapshot-mismatch error. 2. Render a CLI record with a changed catalog, master list or registry input. Expect the corresponding mismatch. | `AssessmentApiTests`<br>`AssessmentStoreTests`<br>`FreezingTests`<br>`AssessmentsV1Tests` |
| B34 | 1. Save a record citing page, code and ordinary document excerpts. Download its Markdown. 2. Activate a new snapshot and reopen the old link. Expect the earlier-snapshot banner, original frozen content and excerpts, and byte-identical Markdown with page lines only. | `AssessmentIdentityTests`<br>`AssessmentStoreTests`<br>`AssessmentUiTests`<br>`TracesTests` |
| B35 | 1. As manager, select **Start a new assessment from this one** on an earlier saved assessment. Expect its request id and description on the active snapshot, empty findings and a backlink. 2. Search, trace and save the successor. Expect **Started from** to lead to the earlier record. | `AssessmentSuccessorTests`<br>`AssessmentUiTests`<br>`ImpactUiTests` |
| B36 | 1. Preview and download a draft. Activate a different synthetic snapshot. 2. Attempt another draft action. Expect a snapshot-change message and the draft to be discarded. Expect the downloaded file to be unchanged. | `AssessmentApiTests`<br>`AssessmentUiTests`<br>`ImpactUiTests` |
| B37 | 1. Run the pilot and design corpus with their recorded inputs. Compare lead and path identity, order and steps, C4 views and assessments against the baseline. 2. Check every difference against B37's exhaustive list. Expect no other byte changes. | `impact-corpus.test.mjs`<br>`ConformanceTests`<br>`npm run acceptance:c4` |
| B38 | 1. Open a `selected-document` citation without page front matter. Expect its path, lines, commit and role with no metadata gap. 2. Export the assessment. Expect the citation metadata and no ordinary-document excerpt. | `EvidenceTextTests`<br>`ImpactPublicationTests`<br>`TracesTests`<br>design corpus |
| B39 | 1. Trace a reviewed-link crossing and record its destination as a likely impact with no evidence IRI. Expect preview, save and export to show the two supporting links and catalog commit. 2. Cite a path with no arriving crossing or evidence. Expect validation to fail in the workspace and CLI. | `CrossingSupportTests`<br>`AssessmentUiTests`<br>Meaning corpus |
| B40 | 1. Trace a high-fan-out node at depth 6. Expect 500 paths in traversal order, one `paths-truncated` gap, and a reason suggesting fewer starts or a lower depth. 2. Trace a smaller set. Expect no truncation gap. 3. Cite a path from a later start by itself, then combine it with an earlier start that fills the trace. Expect the same refusal in a workspace preview and CLI render when the path is outside the bound. | `ImpactPerformanceTests`<br>[`BoundTests`](../../../runtime/RuntimeKnowledge.Tests/Impact/BoundTests.cs#L47)<br>Trace limit citation check |

## Quality checks

| Id | Check and expected result | Executable checks |
| --- | --- | --- |
| Q1 | Run 100 search calls and 100 depth-4 traces from one start against the 10,000-node, 50,000-assertion reference fixture. Expect API p95 at most 2 s for search and 5 s for paths. On a deployed measurement, record revision, fixture and runtime configuration. | `ImpactPerformanceTests` |
| Q2 | Request every impact and assessment route anonymously and every privileged write as a reader. Expect unauthenticated calls to be refused and save, edit and successor to return 403 to a reader. | `ImpactApiTests`, `AssessmentApiTests`, `AssessmentSuccessorTests` |
| Q3 | Repeat search, trace, preview and render with identical pinned inputs. Expect byte-identical JSON and Markdown, including the B23 comparison. | `ConformanceTests`, `AssessmentIdentityTests`, `impact-corpus.test.mjs` |
| Q4 | Put `<script>`, a pipe and a heading in a draft reason and page excerpt. Render and inspect the result. Expect inert text and unchanged Markdown structure. | `FreezingTests`, `TracesTests`, `AssessmentUiTests`, Confluence corpus |
| Q5 | Save and download an assessment, restart, activate a second synthetic snapshot and rehearse replay. Expect the frozen content and Markdown to reopen unchanged. In a disposable store use the interrupted-write fixture and expect no partial record. | `AssessmentIdentityTests`, `AssessmentStoreTests`, `Browser` persistence |
| Q6 | Starting from search, use the keyboard to select a lead, trace, preview and save a draft. Run axe on the search, trace, draft and saved views. Expect all controls to be reachable and zero serious or critical WCAG 2.2 AA violations. | `Browser`, `ImpactUiTests`, `AssessmentUiTests` |
| Q7 | Check the built Confluence `dist/`, public API spec and unauthenticated responses for the fixture's page lines. Expect zero matches. | `ImpactPublicationTests`, `impact-publication.test.mjs` |

## Running the executable checks

After approving the local checks, run this fragment from the repository root on the Mac. The test run is the operator's automated walkthrough. The terminal highlights failed checks and prints the evidence directory. The operator confirms the result for the record.

```bash
(
  export WORKSPACE_PORT=18087
  evidence_root=$(mktemp -d) || exit 1
  if ! (npm ci --no-audit --no-fund && node node_modules/playwright/cli.js install chromium) >"$evidence_root/setup.log" 2>&1; then
    printf 'FAIL acceptance setup. See %s\n' "$evidence_root/setup.log" >&2
    exit 1
  fi
  result=0
  if ! bash deploy/workspace/acceptance.sh local "$evidence_root/local" >"$evidence_root/runner.log" 2>&1; then
    printf 'FAIL local acceptance. See %s\n' "$evidence_root/runner.log" >&2
    if test -f "$evidence_root/local/checks.tsv"; then
      awk -F '\t' '$2 == "fail" { print "  " $1 ": " $3 }' "$evidence_root/local/checks.tsv" >&2
    fi
    result=1
  fi
  if ! npm run acceptance:c4 >"$evidence_root/c4.log" 2>&1; then
    printf 'FAIL C4 acceptance. See %s\n' "$evidence_root/c4.log" >&2
    result=1
  fi
  printf 'Evidence saved in %s\n' "$evidence_root"
  exit "$result"
)
```

For the home-lab browser and persistence run, use the PowerShell launcher in the [runbook](05-runbook.md#home-lab). It runs against the installed release and records the deployment revision. Use the supplemental launcher for scenarios that need other fixtures. Record any gap in deployed coverage and any approval to use local evidence in the results below.

### Select a corpus snapshot

Start with a workspace assigned to synthetic acceptance. Record its active manifest using `replay describe-current` so you can restore it. The Confluence, Meaning and paging bundles are under `test/impact-corpus/objects`. The `manifest` in each scenario's `steps.json` selects the snapshot for the given step. The corresponding `argv`, `inputs/` and `expected/` entries show the source, input and expected output for that step.

Upload the corpus object directory and stage and activate the selected manifest through the [workspace publisher commands](../runtime-knowledge-workspace/05-runbook.md#operate). After activation, use the signed-in workspace or its `/api/docs` to follow the scenario. Record the actual digest beside the result. For scenarios involving snapshot change, leave the earlier record or draft open while activating the second manifest. Restore the original fixture after those checks using the [snapshot rollback procedure](05-runbook.md#recover).

### Supplemental home-lab checks for review

The supplemental launcher uses the reviewed home-lab release and starts from the recorded Order Fulfilment fixture. It prompts for the same fixture accounts, records the outcome of each check and restores the original active snapshot. It saves a synthetic assessment and its successor, which stay in the fixture journal.

- **Confluence and document evidence.** Check supported and unsupported leads, unavailable text and ordinary documents, and compare the assessment Markdown with the pinned command-line baseline. Verify that injected text stays inert and page excerpts stay out of the public catalog and API specification.
- **Relationships, access and snapshot changes.** Check the directions and gaps from the master list, reviewed crossings in both directions, specialization, and the behaviour with the reviewed link removed. Verify sign-in and write permissions. Open a draft, change snapshots, and verify that the draft is discarded, the old saved record remains readable, and a successor links back to it.
- **Paging and the reference graph.** Page through 250 leads, verify the saved-list page limit, and compare the C4 binding and context diagram with the pilot. On the original 10,000-node and 50,000-assertion reference graph, run the 100 search and trace measurements, verify the 500-path cap and check that the API refuses a path outside the bounded trace.

The deployed suite covers these fixture outcomes. The disposable .NET suite exercises the interrupted-write fault injection, the 51-record saved-list case and the full command-line compatibility baseline.

## Results

Record pass, fail or blocked per id and environment. For behaviours, record both the walkthrough and executable results, the date and the walkthrough operator. For quality attributes, record the check, result, date and operator. Keep the release, fixture digest and evidence location with the run.

James Mitchell approved the plain-language local checks on 28 November 2026. Codex ran them on the Mac the same day from the user-phase draft based on `7f07af85b0c7ad86ade19abc19db5df75be159ed`. The evidence directory for that draft run is `division-198-acceptance.L0P290`.

On 28 November 2026, James accepted the reported depth-6 preview heap failure for this feature. The result remains recorded as a failure. Chunking the working set and measuring peak memory in the deployed API runtime are tracked in [#241](https://github.com/jamiemitchellconsultants/division-ontology/issues/241).

| Check | Result on the Mac draft |
| --- | --- |
| Node and C4 | The Node suite passed 307 of 307. The C4 runner passed its 15 acceptance tests and reported that the working tree was modified. |
| .NET | 565 of 566 passed, including the new B40 bounded-citation case. The depth-6 preview heap assertion was the sole failure. |
| Q1 | Search p95 was 233 ms and depth-4 paths p95 was 108 ms. A bounded depth-6 trace returned 2,426,444 bytes in 1,595 ms. The five-trace depth-6 preview took 1,510 ms in the full suite and the test process reported 1,089 MiB against its 1 GiB assertion. In an isolated run the same test passed in 537 ms with a reported heap of 752 MiB. Both figures are managed heap measurements of the complete test process. |
| Local browser, Q5 and Q6 | After installing the locked accessibility dependency, the browser rerun passed with zero axe violations on the checked impact and assessment views. Assessment version 2 survived restart and replay with the same frozen record and Markdown. The replay digest matched at journal position 430. The synthetic snapshot was `de9c812591f8f5eb070c31d6f39b54b0019818d545333917ecf1818c6b622cb7`. |

### Clean Mac run on 28 November 2026

Codex ran the approved automated walkthrough and executable checks from clean revision `8adff907de92ecea3861bd4e76eb0aa309d35b2b`. Evidence is in `division-198-clean.6nBRws`. The local run had one accepted failure.

| Check | Clean result |
| --- | --- |
| Node and C4 | 307 Node tests and 15 C4 acceptance tests passed. The C4 runner reported a clean checkout. |
| .NET and Q1 | 565 of 566 passed. Search p95 was 201 ms and depth-4 paths p95 was 102 ms. A bounded depth-6 trace returned 2,426,444 bytes in 953 ms. Preview took 902 ms and the test process reported 1,027 MiB against the 1 GiB heap assertion. This was the previously accepted failure tracked in #241. |
| Browser, Q5 and Q6 | The browser walkthrough, restart and replay checks passed on synthetic snapshot `a5b0ecc9fde8bbabc54e035bedd84371a5f6fbe579899ab2af2950a46c53b42e`. Axe reported zero violations on the checked impact and assessment views. Assessment version 2 had the same frozen content and Markdown after restart and replay. The replay digest matched at journal position 430. |
| Home-lab configuration | The Compose configuration check passed. |

### Home lab on 28 November 2026

James Mitchell ran the automated walkthrough and deployed executable checks on `<home-lab-host>` via local Caddy. The runner reported **8 of 8 scripted checks passed** in `evidence-eafe9d0e-10f3-4432-96c0-27f52474d500`. It used acceptance checkout `8adff907de92ecea3861bd4e76eb0aa309d35b2b` and [workspace images for `7f07af8`](https://github.com/jamiemitchellconsultants/division-ontology/actions/runs/46156566902).

| Deployed check | Result |
| --- | --- |
| Fixture upgrade | The verified old fixture `540da809651de4e416cb00a13299143f0b56fa81c73e530ad8913d9f23f3d927` had no `impactInput`. The launcher rebuilt it, recorded and activated `559358a29a3094efe0064a5d45d7aa69fa93b93bf53279e0eaee9ed274eadb99`, and confirmed that the same three synthetic sources were present. The new manifest's hash and `impactInput` entry were verified. |
| Browser and API | The reader found a supported lead, traced a path, previewed a draft, verified the Markdown download and was forbidden to save. The manager saved and revised a draft. The reader reopened the saved record with identical frozen content and Markdown, and history retained both versions with their editor and time. The saved list included the assessment. |
| Q5 restart and replay | The same version 2 record and Markdown reopened after restart and replay. The live, rebuilt and active projections reported the same digest `fd726d35396dfa96f56a25dc74f4cea7d188d7bf0108b96da848532b79641157` at journal position 892. |
| Q6 browser accessibility | The impact journey used the keyboard and the impact, draft and saved views each reported zero axe violations. |

The standard home-lab run used the Order Fulfilment fixture. The supplemental run below covers the additional fixtures. The standard runner's deferred independent reviewer item belongs to the runtime workspace follow-up [#65](https://github.com/jamiemitchellconsultants/division-ontology/issues/65).

### Supplemental Mac verification on 28 November 2026

Codex verified the supplemental launcher on a disposable Mac deployment. All ten check groups passed. The 100-run p95 was 118 ms for search and 68 ms for depth-four traces, and the API refused a citation outside the 500 returned paths. The synthetic Order Fulfilment snapshot `cbdf144ea31b59dd9daf7cb984085ce4fb7d53e150e4150655ae59739baf0cd4` was restored. Evidence is in `division-198-supp.pVKtDl/deployable.log`.

### Supplemental home-lab results on 28 November 2026

James Mitchell ran the automated walkthrough and executable checks on `<home-lab-host>` via local Caddy. All **10 of 10 supplemental check groups passed** on workspace release `7f07af85b0c7ad86ade19abc19db5df75be159ed` with acceptance checkout `eaea2d92f57f25f745aa8203744a68751e161aa0`. The run also passed fixture and HTTPS ingress preflight. `run.json`, `impact-fixtures.log` and the eight manifest digests in `impact-fixtures.json` are in `<acceptance-root>\division-198-acceptance\evidence-db69290c-0a22-41e4-a1d4-078f381e8e7f`.

| Deployed check | Walkthrough and executable result |
| --- | --- |
| Confluence and document evidence (B1–B3, B5, B23, B25–B27, B29, B38, Q3, Q4, Q7) | Passed the fixture checks for supported and unsupported leads, excerpts, missing metadata and text, and an unmapped view. The selected Markdown matched the pinned CLI output byte for byte. Repeat search, path and preview responses matched. Injected markup stayed inert, and the cited lines were absent from the public catalog and API specification. |
| Relationships and pilot (B6–B14, B28, B37, B39) | Passed the tested master-list paths and gaps, reviewed crossings in both directions, the specialization boundary and the unlinked variant. Preview accepted a reviewed crossing without an evidence IRI. The pilot binding and its code excerpt were present, and the context diagram matched the CLI baseline. |
| Access and pagination (B15, B19, B21, B31, Q2) | All checked routes returned 401 without sign-in. Save, edit and successor returned 403 for a reader, and preview refused a sign-off field. Lead pages returned 100, 100 and 50 unique results. The saved list advanced its cursor on a one-record page and rejected a limit of 51. |
| Snapshot change (B33–B36, Q5) | An open draft was discarded after activation. The earlier synthetic assessment reopened with the same frozen content and Markdown, edits were refused, and its saved successor linked back to it. |
| Reference graph (B40, Q1) | On the 10,000-node, 50,000-assertion fixture, p95 was **189 ms for search** and **88.5 ms for depth-four paths**, from 100 requests each. The bounded depth-six trace returned 500 paths and a truncation gap. Preview refused a citation outside that bound. |
| Snapshot restoration | The runner restored Order Fulfilment snapshot `559358a29a3094efe0064a5d45d7aa69fa93b93bf53279e0eaee9ed274eadb99`. A separate server check confirmed it was active at journal position 903. The synthetic assessment and its successor remain in the acceptance journal. |

Q1 used reference manifest `9b90d053b19e31f82d74309ad08af4f3ef325ccaccb3d47463fda775b97eaf1f` and the Linux amd64 API image at digest `sha256:28176ba302df9a3bb24db1b787021d991457f99ffef5797934fefcd473172ac6`. Docker applied no explicit per-container CPU or memory limit to the API. The timings include the signed-in browser request through local Caddy.

### Accepted coverage exceptions

On 28 November 2026, James Mitchell accepted the passing local executable evidence for the following checks in #198.

- Interrupted-write fault injection in the disposable assessment store (B18, Q5).
- Saved-list pagination with the 51-record fixture (B21).
- The full pinned command-line regression corpus (B24, B37).

The home-lab evidence covers the related deployed scenarios recorded above. The separately accepted local preview heap result remains recorded as a failure and is tracked in [#241](https://github.com/jamiemitchellconsultants/division-ontology/issues/241).
