---
feature: 244
slug: bound-workspace-api-working-sets
phase: architect
sources: [01-vision.md, 02-behaviours.md]
---

# Bound workspace API working sets

## Components

| Component | Responsibility | Behaviours and quality attributes |
| --- | --- | --- |
| Bundle publisher and replay, `RuntimeKnowledge.Worker` and `RuntimeKnowledge.Store` | Verify existing manifests and evidence objects, build the indexed impact projection, publish readiness with the derived rows, and rebuild the same projection from journaled activations. | B1, B2, Q1, Q4 |
| Impact snapshot reader, `RuntimeKnowledge.Store` and `RuntimeKnowledge.Api` | Pin an active generation and snapshot in a read transaction, perform ordered page and keyed reads, and share a byte-accounted cache of immutable blocks. | B1–B5, Q1, Q2, Q4 |
| Shared .NET impact engine and CLI, `RuntimeKnowledge.Impact` | Own lead matching and ordering, trace traversal, diagnostics, evidence, path IDs and assessment citation validation. The API supplies a PostgreSQL snapshot reader. The CLI supplies a reader over the verified bundle for offline use. | B1–B5, Q1, Q2, Q4 |
| Graph and contribution reads, `RuntimeKnowledge.Store` | Keep the graph walk in its existing store. Page active annotations and codifying contributions by target and contribution ID. Reuse first pages for repeated owners, and bind continuation to the same workspace view. | B6–B8, Q1, Q4 |
| Workspace API, OpenAPI and Web client | Authorize every read, describe graph and contribution continuation separately, and present the first and later contribution pages in the graph inspector and detail views. | B2, B3, B5–B8, Q1, Q4 |
| Semantic search, `RuntimeKnowledge.Store` and PostgreSQL | Check eligibility and rank exact cosine scores on narrow rows, then fetch result payloads for the selected hits in the same transaction. | B9, Q3, Q4 |
| Deployment and acceptance harness | Run pinned fixtures against deployed releases and record API memory, result parity and PostgreSQL resource use. | Q1–Q4 |

## Structure

```mermaid
flowchart LR
    Bundle[Verified snapshot bundle] --> Publisher[Publisher and replay]
    Publisher --> Impact[(Indexed impact projection)]
    CLI[Offline CLI] --> Engine[Shared impact engine]
    Bundle --> CLI
    Reader[Workspace reader] --> API[Authenticated workspace API]
    API --> Engine
    Engine --> SnapshotReader[Snapshot reader and byte-budgeted cache]
    SnapshotReader --> Impact
    API --> Graph[Graph and contribution reads]
    API --> Search[Exact semantic search]
    Graph --> Workspace[(Workspace PostgreSQL)]
    Search --> Workspace
```

### Snapshot projection and read lifetime

The publisher writes a versioned PostgreSQL projection keyed by generation and snapshot. Its indexed rows cover snapshot identity and coverage, nodes and catalog concepts, incident assertions, reviewed term memberships and bindings, and evidence descriptors and blocks. Evidence descriptors carry the verified identity and page metadata and refer to separately readable content blocks. Source order and assertion order remain available for stable ties. The publisher indexes term memberships and link records so large sets of equivalent terms can be expanded in batches at read time. The projection does not store every possible crossing pair.

The publisher builds from the original immutable bundles. For the impact projection it verifies and processes bounded pieces of the input and evidence, with a private temporary spool where a second pass is needed. It publishes a readiness record containing the format and deterministic projection digest with the completed rows. Initial stage, repair and replay share that writer. Activation checks readiness for the same generation before moving the active pointer. Building or repairing substantial data happens outside the journal-head lock.

An API request resolves the active pointer and validates the caller's snapshot pin when it opens a repeatable-read transaction. Its reader uses that generation, snapshot and format for the whole calculation, and closes the transaction once it has read the data needed for the result. A replay or activation cannot make an in-flight calculation mix versions. The cache key includes the same identity and block key, and buffer leases count against the cache even when old-snapshot entries have been marked for eviction.

The starting budgets are **64 MiB per API instance** for cached decoded blocks and **16 MiB per active impact request** for temporary read and diagnostic buffers. These are architecture allocations inside the 800 MiB acceptance ceiling. They include live buffer leases and concurrent fills. Ordinary data is read in windows of at most 1 MiB decoded and evidence content in blocks of at most 256 KiB. Larger variable-size values are read sequentially. The engine uses at most 128 MiB of private local temporary storage per impact request for exact intermediate reductions that exceed the buffer allocation, and cleans it up when the request ends. The deployment records peak process memory, spill footprint, and final response assembly and serialization. Each operation assembles its result once to avoid whole-result clones.

### Impact search, traces and assessments

- **Impact search.** The engine scans or seeks compact lead descriptors in bounded windows. The existing .NET matcher defines rank and the ordinal tie order. It retains only the next 101 eligible keys after the cursor, including the lookahead, and loads full lead fields and page evidence for the returned page. Registry and coverage facts are read separately. Missing-evidence diagnostics for all supported matches are reduced in canonical order for the whole query, including matches earlier or later than the returned page. Publisher-produced diagnostic facts use the shared evidence rules and the pinned verified inputs.
- **Trace.** The engine keeps its depth-first walk and cycle check. It reads bounded windows of edge descriptors using the current target, assertion, type and direction comparisons, followed by original construction order for stable ties. Ordered assertion and binding records merge with ordered reviewed-term candidates. The engine collects the same skipped-relationship, boundary and evidence diagnostics under the existing visit and depth rules, including facts from eligible edges that contribute no returned path. Only emitted steps need the complete evidence payload. The 501st valid path establishes truncation. Canonical step serialization still provides path IDs.
- **Assessments.** Preview, save and edit use the same trace reduction as the CLI. Each trace contributes the selected cited paths and the diagnostics needed to freeze the record, including trace membership for deciding which gaps apply. Uncited result objects can be released as the trace advances. Validation and freezing share the reduced results within one request and use the existing journal transaction for the write.

### Graph contribution pages

The store uses a shared keyset reader for annotations and codifying contributions. It selects at most 51 active contribution IDs per owner in the current view and loads the first 50 payloads. An index on the annotation target supports the annotation reader. A derived lookup from published relationship key to runtime contribution ID supports codifications. Maintain that lookup with a database trigger in the contribution write transaction and rebuild it from the authoritative contribution projection. Backfill and check it before enabling the reader.

Entity detail and relationship detail carry the first collection page. Traversal puts annotation pages on its existing distinct entity contexts. It emits each codifying contribution page once in a collection keyed by published relationship, and the path steps identify the collection through their existing published relationship key. The traversal store resolves each distinct owner once per graph page. The graph response carries an independent next cursor for each collection with more entries.

The authenticated contribution continuation operation takes collection type, target and cursor. Its cursor binds the request, generation, snapshot, journal head and last contribution ID. Validate shape and target before testing staleness. The operation returns only the next collection page and its next cursor. It does not re-run the graph walk. Update Web, the committed OpenAPI contract and its examples together. The Web client appends pages to the selected collection and restarts that collection on staleness.

### Semantic search

Use the existing PostgreSQL transaction to check the generation, snapshot, embedding profile, contribution revision and removal state. Compute the existing cosine score for eligible embedding jobs. The ranking stage carries the score and identifiers only and selects the requested top hits by score and original tie key. Fetch entity, annotation and input payloads for those hits and emit them in the chosen order in the same transaction. The index-pending signal uses the existing checks. The deployed query memory allowance is set from the Q3 baseline and checked at the existing API concurrency.

## Deployment and runtime

1. Apply additive projection and index migrations. Upgrade the publisher, keep the legacy package during the rollback window and prepare both representations for eligible snapshots in that window. Repair and verify v2 readiness for the active and staged snapshots and all activated snapshots included in replay verification. Drain old publisher invocations before enabling the v2-only API reader. Rebuild and compare the deterministic per-format impact digests on the same journal prefix before replay cutover.
2. Roll the API and workspace UI after readiness checks pass. Use the existing PostgreSQL and publisher object-store access. API instances load indexed pages through the existing read roles. A rollback during the window restores the previous API and UI against the compatibility packages, while the publisher completes repair. Retire compatibility writes through a later migration after the rollback window has closed and replay parity has been verified.
3. Qualify the fixed release and baseline in a deployed environment with the existing AWS allocation, timeout and concurrency. Group Lambda `REPORT` memory readings by execution environment and correlate them with invocation IDs and workload labels. Isolate baseline and candidate environments because warm readings can include a prior invocation's peak. Record failed invocations and check the serialized response envelope on the repeated-owner and distinct-owner graph cases, as well as the impact cases. The buffered Lambda response limit applies to the whole response. [Lambda reporting](https://docs.aws.amazon.com/lambda/latest/dg/monitoring-cloudwatchlogs-view.html) · [Lambda quotas](https://docs.aws.amazon.com/lambda/latest/dg/gettingstarted-limits.html)
4. Measure PostgreSQL in isolated baseline and candidate runs with the same database configuration, warm-up and inputs. Use the database container's high-water measurement above idle, `pg_stat_statements` temporary-block deltas and per-statement timings from the client for p95. Enable the statistics extension in the qualification deployment before both runs. Record the numeric database budget before running the candidate. [PostgreSQL 16 statistics](https://www.postgresql.org/docs/16/pgstatstatements.html)

## Traceability

| ID | Components or mechanisms |
| --- | --- |
| B1 | Publisher repair from existing bundles, indexed projection, shared engine and bounded reader |
| B2 | API snapshot pin, repeatable-read scope and generation-aware cache |
| B3 | Shared lead matcher, bounded key selection, page evidence and query-wide diagnostics |
| B4 | Shared depth-first engine, ordered edge descriptor windows, exact diagnostics and canonical step serialization |
| B5 | Shared per-trace citation reduction, assessment validation and journaled freeze |
| B6 | Indexed 50-entry collection reader, detail and continuation operations |
| B7 | Graph walk, distinct collection owners and independent Web paging |
| B8 | Authenticated continuation operation, parameter binding and snapshot/journal staleness |
| B9 | Exact scoring of eligible IDs and ordered payload lookup in one database transaction |
| Q1 | Bounded projection windows, byte-accounted cache, per-request working memory, deployed high-water record and workload sweep |
| Q2 | Warm and cold impact reader benchmarks and maximum preview timing in the acceptance harness |
| Q3 | Deployed database baseline and candidate runs, narrow ranking, peak memory and temporary I/O records |
| Q4 | Pinned manifest and vector comparisons, CLI/API parity, access checks and replay digest |

## Decisions

- [0037 — Store impact snapshots as an indexed projection](../../adr/0037-store-impact-snapshots-as-an-indexed-projection.md)
- [0038 — Read impact edges and evidence in bounded windows](../../adr/0038-read-impact-edges-and-evidence-in-bounded-windows.md)
- [0039 — Page contributions independently of graph paths](../../adr/0039-page-contributions-independently-of-graph-paths.md)
- [0040 — Rank semantic hits before fetching result bodies](../../adr/0040-rank-semantic-hits-before-fetching-result-bodies.md)
- [0041 — Qualify API and database working sets separately](../../adr/0041-qualify-api-and-database-working-sets-separately.md)
