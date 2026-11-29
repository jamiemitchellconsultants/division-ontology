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
| Graph and contribution reads, `RuntimeKnowledge.Store` | Run the existing graph walk, seek contribution descriptors by owner and contribution ID, and read record parts by generation and revision. Maintain the indexes and derived record parts with contribution writes and replay. | B8, B10–B12, Q1, Q4, Q5 |
| Workspace API, OpenAPI and Web client | Authorize collection and record reads, assemble pages under the serialized transport budget, and expose graph, collection and record continuations independently. Present the pages and resumable record view in the workspace. | B2, B3, B5, B8, B10–B12, Q1, Q4, Q5 |
| Semantic search, `RuntimeKnowledge.Store` and PostgreSQL | Check eligibility and rank exact cosine scores on narrow rows, then fetch result payloads for the selected hits in the same transaction. | B9, Q3, Q4 |
| Deployment and acceptance harness | Run pinned fixtures against deployed releases and record API memory, serialized response bytes, result parity and PostgreSQL resource use. | Q1–Q5 |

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

### Graph contribution pages and the response envelope

The store uses indexed keyset reads to select up to 51 active descriptors per owner in one repeatable-read workspace view. Descriptors contain the contribution ID, revision, kind and raw wire-record size. They give the page count and lookahead before the API asks for any record bytes. The annotation index seeks by target and contribution ID. The codification index seeks by published relationship and contribution ID. Maintain both the lookup and the wire-record metadata in the contribution write transaction, with the same database projection for old writers and replay.

The API uses a shared response writer with a 5 MiB envelope budget for detail, collection continuations, traversal attachments and record parts. Account for UTF-8 after both the body serializer and the buffered Lambda proxy serialization, including body escaping, headers, wrapper fields and the space for continuation values. Set the response headers before sizing and reserve space for the final continuation values. The Lambda adapter verifies the final envelope before releasing the response. Local and home-lab adapters apply the same envelope calculation to the graph contribution responses so fixture pagination is portable. Stage at most one candidate at a time and stop counting at the available budget. A record too large for a fresh standalone collection page becomes a compact reference containing its ID, revision, kind and open token. If the record would fit on a fresh page but the current page has insufficient space, stop before it and continue from that record. Pages take at most 50 entries, including references. A standalone continuation with remaining entries advances by at least one.

Entity and relationship detail carry the first collection page. Traversal retains its existing walk and cursor, with annotations on distinct entity contexts and codifying pages keyed by published relationship. For path pages whose base fields and continuation metadata fit, reserve those bytes first and use one remaining budget for all owners. Fill each distinct entity in response order, then each distinct relationship in first-path occurrence order. Each owner gets the fitting prefix and a continuation when entries remain. Use an explicit start position for an owner with pending entries and a zero-entry prefix. The continuation operation takes collection kind, owner and cursor, validates shape and target before staleness, and binds generation, snapshot, journal head and the last emitted contribution ID or start position. Fetching a collection page leaves the graph cursor at its current position.

### Resumable contribution records

A database projection prepares the UTF-8 wire record and metadata for each active revision. Store records larger than 256 KiB as independently addressed 256 KiB parts keyed by generation, contribution ID, revision and part ordinal. Smaller records can be read as one bounded part. The wire record represents the complete existing contribution JSON, including every provenance field. Record the total length, digest and part count, and derive them in the same write transaction as the contribution and its codification lookup. Backfill from existing rows, verify each projected revision and digest before enabling the read path, and rebuild through replay. Revision replacement or removal retires the old parts in the same transaction.

The API exposes an authenticated record read that accepts the open token or a record continuation and returns one part, encoded as base64 in JSON with its position and the next token if any. Tokens bind the owner and collection kind, generation, snapshot, journal head, contribution ID, revision and next part. On every read verify reader access, the active view, the record's membership in the named collection and the part bounds. The response-budget writer also measures this envelope. The Web client opens the record from its collection reference, decodes UTF-8 across part boundaries, and retains the next unread token with the open view so a failed fetch can resume. It verifies the reconstructed record against its length and digest and discards incomplete data on staleness. Update Web, the committed OpenAPI contract and its examples together.

### Semantic search

Use the existing PostgreSQL transaction to check the generation, snapshot, embedding profile, contribution revision and removal state. Compute the existing cosine score for eligible embedding jobs. The ranking stage carries the score and identifiers only and selects the requested top hits by score and original tie key. Fetch entity, annotation and input payloads for those hits and emit them in the chosen order in the same transaction. The index-pending signal uses the existing checks. The deployed query memory allowance is set from the Q3 baseline and checked at the existing API concurrency.

## Deployment and runtime

1. Apply additive projection and index migrations. Upgrade the publisher, keep the legacy package during the rollback window and prepare both representations for eligible snapshots in that window. Repair and verify v2 readiness for the active and staged snapshots and all activated snapshots included in replay verification. Drain old publisher invocations before enabling the v2-only API reader. Rebuild and compare the deterministic per-format impact digests on the same journal prefix before replay cutover.
2. Roll the API and workspace UI after readiness checks pass. Use the existing PostgreSQL and publisher object-store access. API instances load indexed pages through the existing read roles. A rollback during the window restores the previous API and UI against the compatibility packages, while the publisher completes repair. Retire compatibility writes through a later migration after the rollback window has closed and replay parity has been verified.
3. Apply the contribution projection migration and backfill before enabling the new API and Web contract. Reconcile projection metadata, parts and the codification index against the current generation before read cutover. Qualification runs the fixed release and baseline with the existing AWS allocation, timeout and concurrency. Group Lambda `REPORT` memory readings by execution environment and correlate them with invocation IDs and workload labels. Isolate baseline and candidate environments because warm readings can include a prior invocation's peak. Record failed invocations and measure the byte length of the actual marshalled Lambda response, including its headers and wrapper, for every Q5 case. Capture response sizes, fixture IDs, continuation progress and parity hashes without logging record bodies. [Lambda reporting](https://docs.aws.amazon.com/lambda/latest/dg/monitoring-cloudwatchlogs-view.html) · [Lambda quotas](https://docs.aws.amazon.com/lambda/latest/dg/gettingstarted-limits.html)
4. Measure PostgreSQL in isolated baseline and candidate runs with the same database configuration, warm-up and inputs. Use the database container's high-water measurement above idle, `pg_stat_statements` temporary-block deltas and per-statement timings from the client for p95. Enable the statistics extension in the qualification deployment before both runs. Record the numeric database budget before running the candidate. [PostgreSQL 16 statistics](https://www.postgresql.org/docs/16/pgstatstatements.html)

| Environment | Where and how it runs | Who can reach it |
| --- | --- | --- |
| Mac development | Existing Docker Compose services for API, Web, worker and database | Local fixture users with workspace roles |
| Home lab | Existing workspace images behind shared Caddy | Readers and managers configured for the home-lab workspace |
| AWS | Existing API Gateway and Lambda API, scheduled publisher and indexer, and static Web hosting | Readers and managers configured for the deployed workspace |

| Dependency | Mac development | Home lab | AWS |
| --- | --- | --- | --- |
| Identity | Local Keycloak | Shared Keycloak | Entra ID |
| Projection, journal and contribution record parts | Local PostgreSQL with AGE and pgvector | Persistent workspace PostgreSQL with AGE and pgvector | PostgreSQL with AGE and pgvector on the workspace database host |
| Bundle storage | MinIO through the publisher | MinIO through the publisher | Private S3 through the publisher |
| Semantic query embeddings | Configured local model | LocalAI embedding endpoint | Bedrock embedding adapter |
| Response and memory evidence | In-process Lambda envelope fixtures and container metrics | Same envelope fixtures against the deployed container | Actual marshalled responses and Lambda execution-environment memory |

### Architect's calls for the amendment

- Keep contribution record parts in the existing database and under the workspace read policy, with recovery from the contribution projection and journal.
- Use one part per authenticated read and retain resume state in the open Web view. This avoids storing protected partial content outside the workspace view.
- Use the same response envelope calculation on every host. Accept the release using the actual deployed Lambda bytes.

## Traceability

| ID | Components or mechanisms |
| --- | --- |
| B1 | Publisher repair from existing bundles, indexed projection, shared engine and bounded reader |
| B2 | API snapshot pin, repeatable-read scope and generation-aware cache |
| B3 | Shared lead matcher, bounded key selection, page evidence and query-wide diagnostics |
| B4 | Shared depth-first engine, ordered edge descriptor windows, exact diagnostics and canonical step serialization |
| B5 | Shared per-trace citation reduction, assessment validation and journaled freeze |
| B8 | Authenticated continuation operation, parameter binding and snapshot/journal staleness |
| B9 | Exact scoring of eligible IDs and ordered payload lookup in one database transaction |
| B10 | Indexed descriptor reads, shared response-budget writer and forward-only collection cursor |
| B11 | Existing graph walk, traversal-wide attachment allocation, distinct collection owners and start continuations |
| B12 | Per-revision record parts, authorised resumable API and Web view, and exact reconstruction check |
| Q1 | Bounded projection windows, byte-accounted cache, per-request working memory, contribution size cases and deployed high-water record |
| Q2 | Warm and cold impact reader benchmarks and maximum preview timing in the acceptance harness |
| Q3 | Deployed database baseline and candidate runs, narrow ranking, peak memory and temporary I/O records |
| Q4 | Pinned manifest and vector comparisons, CLI/API parity, access checks and replay digest |
| Q5 | Buffered Lambda envelope measurement for detail, graph attachments, collection continuations and resumed record reads |

## Decisions

- [0037 — Store impact snapshots as an indexed projection](../../adr/0037-store-impact-snapshots-as-an-indexed-projection.md)
- [0038 — Read impact edges and evidence in bounded windows](../../adr/0038-read-impact-edges-and-evidence-in-bounded-windows.md)
- [0040 — Rank semantic hits before fetching result bodies](../../adr/0040-rank-semantic-hits-before-fetching-result-bodies.md)
- [0042 — Budget contribution pages by serialized response bytes](../../adr/0042-budget-contribution-pages-by-serialized-response-bytes.md)
- [0043 — Read oversized contribution revisions in parts](../../adr/0043-read-oversized-contribution-revisions-in-parts.md)
- [0044 — Measure serialized envelopes with deployed working sets](../../adr/0044-measure-serialized-envelopes-with-deployed-working-sets.md)
