---
feature: 244
slug: bound-workspace-api-working-sets
phase: analyst
sources: [01-vision.md]
---

# Bound workspace API working sets

## Behaviours

### Predictable impact API memory

#### B1 — Cold and warm reads serve the expected snapshot · P1

**Given** a PublishedKnowledgeSnapshot with impact input that the workspace already accepts, **when** a reader searches or traces on a cold API instance and repeats the same requests on that warm instance, **then** both runs return results for the same snapshot and source revisions, with equal content and ordering. A valid snapshot published before this feature is usable with its existing bundle.

#### B2 — Snapshot activation keeps each result tied to one snapshot · P1

**Given** a reader with an ImpactAssessment draft or search cursor pinned to snapshot A, **when** snapshot B becomes active, **then** an impact read or draft operation that starts afterward with A's snapshot ID or A's cursor receives 409 `snapshotChanged` and no result. A fresh read reports B and its source revisions. A read already in progress either completes with the snapshot it started on or returns the same change error. A result contains evidence from one PublishedKnowledgeSnapshot.

### Reliable impact results

#### B3 — Impact lead pages preserve matches, evidence and gaps · P1

**Given** pinned queries with exact IRI, phrase and token matches, including page evidence and an AssessmentGap associated with a lead beyond the first page, **when** a reader follows a broad query from its first page to exhaustion and runs the exact IRI query, **then** the existing ordered lead results appear once each with their support status, evidence and provenance. Each page returns at most 100 ImpactLeads and preserves the baseline query-wide gaps and coverage. The last page has no next cursor. A malformed cursor or one reused with a different query receives 422 `invalidCursor`.

#### B4 — Impact traces preserve the ordered first 500 paths · P1

**Given** pinned traces that find 499, 500 and more than 500 valid ImpactPaths, including a high-fan-out start, cycles, reviewed bindings, permitted and refused ReviewedLinkCrossings, and unavailable evidence, **when** the same starts and depths are traced through the workspace and the command line, **then** each run returns the baseline path prefix in the same order and with the same IDs, steps, evidence and trace diagnostics. The result reports one `paths-truncated` gap only when a 501st valid path exists.

#### B5 — Assessment operations validate the same citations · P1

**Given** an ImpactAssessment with five traces of twenty starts each at depth six, **when** an authorised user previews, saves or edits it with path and evidence citations present in those bounded results, **then** each operation makes the same validation decision as the baseline and preserves the frozen content, digest and Markdown for the same draft. If a draft cites a path beyond the first 500 or evidence outside its cited paths, each operation refuses it. A refused save or edit creates no revision, and a preview creates no revision.

### Complete access to graph contributions

#### B10 — Contribution pages fit both entry and response limits · P1

**Given** an entity with 123 active KnowledgeAnnotations and a published relationship with 123 active RuntimeRelationships linked through CodificationAssociations, **when** a reader opens detail and follows its collection continuations, **then** each page returns the next entries in contribution-ID order, up to 50 entries and subject to Q5. For a fixture whose entries fit the response budget, the sizes are 50, 50 and 23. For a fixture of 128 KiB annotations, the budget can end a page before 50, and the next page starts at the first unreturned entry. Every non-final standalone page advances by at least one entry and provides a continuation. Each ID appears once, with its full content and provenance available inline or through B12. An empty collection and a fully consumed collection have no next continuation.

#### B11 — Graph attachments share a response budget and continue independently · P1

**Given** a TraversalPage whose paths and endpoint context are within the graph response budget and which reaches both repeated and distinct contribution owners, **when** those paths and their collections are returned, **then** graph path order and path continuation follow the existing traversal semantics. The collections share the response space available after accounting for path, endpoint and continuation metadata. Each collection presents an ordered prefix of up to 50 entries with its own continuation if entries remain. A reached collection with entries and space for zero of them carries a continuation from its beginning. The reader can recover the full collection in the same order as detail, with each contribution appearing once in that collection, while the graph cursor stays at the same position.

#### B12 — An oversized contribution opens in the workspace · P1

**Given** a stored KnowledgeAnnotation or codifying RuntimeRelationship whose full serialized record cannot fit in a standalone collection response, **when** its entry is reached and a reader opens it in the workspace, **then** the collection presents its identity and a way to open that revision. The authorised reader can retrieve the full record in ordered, bounded reads and resume at the next unread part after an interruption. The reconstructed content, revision and provenance match the stored record. The collection entry counts once towards the 50-entry limit, and the collection can continue independently. Each record read requires workspace read access. A malformed or wrong-record continuation receives 422 `invalidCursor`. A continuation used after activation or a contribution change receives 409 `staleCursor`, and the workspace tells the reader to reopen the record. Neither failure returns a partial read from a different revision.

#### B8 — Contribution continuations reject stale views and mismatched requests · P1

**Given** an outstanding contribution continuation, **when** the workspace activates a different PublishedKnowledgeSnapshot or records a contribution change before it is used, **then** the continuation receives 409 `staleCursor` and tells the reader to restart that collection. A malformed cursor or one presented for a different target or collection type receives 422 `invalidCursor`. Both errors return no partial page. The same reader access requirement applies to every page.

### Exact semantic search at larger corpus sizes

#### B9 — Semantic search returns the exact ranked top hits · P1

**Given** pinned semantic queries, embeddings and eligible corpora with ties, scores near the cutoff, stale annotations and no-match cases, **when** a reader searches with limits of 1 and 100 on the same snapshot and embedding profile, **then** hit identities, scores, order, text, provenance and index-pending status match the baseline. Only eligible hits at or above the current cutoff appear, within the requested limit.

## Quality attributes

| ID | Outcome | Measure |
| --- | --- | --- |
| Q1 | Predictable impact API memory and complete access to graph contributions | Peak memory charged to each deployed API instance is at most 800 MiB over the qualification runs, including request parsing and response production. Run at 10,000 nodes and 50,000 assertions and at 20,000 nodes and 100,000 assertions. At the larger size, independently sweep a start with 100, 1,000 and 10,000 eligible edges, and evidence payloads totalling 1, 8 and 32 MiB with valid evidence references. Include cold and warm impact search, broad matches and later pages, depth-six traces, the five-trace preview, the contribution workloads in Q5, and turnover between two snapshots of the larger size. Run AWS qualification with one request and with four concurrent requests across the API deployment. Record each instance's peak, the measured workload and any failed or timed-out request. |
| Q2 | Reliable impact results | On the 10,000-node and 50,000-assertion reference, 100 requests per route meet the existing p95 limits of 2 seconds for impact search and 5 seconds for depth-four paths. The five-trace depth-six preview completes successfully within the deployed request timeout and the existing 30-second reference limit. Every qualified run in Q1 completes without an out-of-memory failure. |
| Q3 | Exact semantic search at larger corpus sizes | On the deployed database, compare identical query and vector fixtures of 10,000 and 20,000 eligible records before and after the change, at one and four concurrent requests. Run at least 100 requests per condition. Record database peak memory above idle, temporary bytes written and query p95. Before testing the candidate, publish a numeric database memory budget for the run at or below available database headroom and the measured baseline peak above idle. At each size and concurrency level, the candidate meets that budget and keeps temporary bytes and query p95 at or below the same-workload baseline. |
| Q4 | All outcomes | The result comparisons use pinned fixture manifests or data revisions, including the baseline and candidate releases, search profile and query vectors where applicable. Compare stable result fields and every returned evidence and provenance field. Anonymous requests and signed-in requests without workspace read access to impact endpoints or contribution continuations receive the established access errors and disclose no protected content. |
| Q5 | Complete access to graph contributions | The deployed B10–B12 workload completes with each buffered Lambda response at or below 5 MiB, including body, headers and the integration wrapper. Measure detail and continuation for 123 small records and for 123 annotations with 128 KiB text. Measure traversal with two distinct owners each having 50 annotations of 70 KiB text, additional repeated owners and a case with no space for one collection's first entry after metadata. Include a stored contribution whose full response exceeds 5 MiB and verify that its resumed reads reconstruct the exact record while each response meets the budget. |

## Uncertainties

| ID | Question | Decision |
| --- | --- | --- |
| U1 | What release size and API memory ceiling are required? | User decision. Qualify up to 20,000 nodes and 100,000 assertions against an 800 MiB peak ceiling, leaving 224 MiB below the current 1 GiB allocation. |
| U2 | What counts as a large node, sizeable evidence payload or concurrent run? | Analyst decision. Use the independent sweeps and concurrency in Q1. The evidence sweep includes cited and uncited data so the run exercises both evidence retrieval and snapshot load. Qualification sizes describe tested capacity. |
| U3 | How should clients continue long contribution lists? | Amended after developer-plan pushback. Pages have a 50-entry maximum and can end earlier to fit the serialized response budget. A continuation belongs to its target, collection type, snapshot and workspace journal position. B8 and B10–B12 supersede the inline annotation completeness expectation in traversal cursor pagination B5. |
| U4 | Which impact evidence and gaps belong on each search page? | Analyst decision. Evidence attached to a lead travels with that lead. Query-wide gaps and coverage keep the existing content and order on each page, including gaps first discovered from matching leads on a later page. |
| U5 | How are existing snapshots and in-progress reads handled? | Analyst decision. B1–B2 carry forward accepted bundles and permit a result pinned to the snapshot at request start. Existing snapshot-specific errors remain the way callers restart stale reads. |
| U6 | Which compatibility fixtures count as evidence? | Analyst decision. Reuse the impact reference and existing crossing, missing-evidence and citation fixtures. Add pinned cardinality boundaries, a wide node, long contribution collections and scored semantic fixtures with cutoff and tie cases. Q4 specifies the run record. |
| U7 | What fixes the database budget and what happens outside the tested range? | Analyst decision. Establish the numeric database budget from the deployed baseline before scoring the candidate. Larger workload guarantees and alternate ranked or approximate search are deferred. |
| U8 | Which connection or storage mechanisms are required? | Deferred to architecture. The analyst acceptance evidence is the result, resource use and behaviour at the workspace boundary. |
| U9 | How should a reader retrieve a single oversized contribution? | User decision. Open the record in the workspace through authenticated, resumable reads. An unchanged stored revision can be fully recovered, including content and provenance. |
| U10 | What budget applies to a contribution response? | Analyst decision. Qualify against a 5 MiB buffered envelope to leave 1 MiB below the AWS transport ceiling. Each graph page shares its available contribution bytes across owners. Confirm each continued collection progresses in order, including an initial empty prefix with a continuation. |
| U11 | Does this amend sizing of graph paths and endpoint context on their own? | Deferred as outside the contribution amendment. B11 budgets contribution attachments for graph pages whose path and endpoint data and continuation metadata already fit. Preserve the existing graph walk and its path semantics. |

## Terms

This feature uses the ontology's existing PublishedKnowledgeSnapshot, ImpactLead, ImpactPath, ReviewedLinkCrossing, AssessmentGap, ImpactAssessment, TraversalPage, KnowledgeAnnotation, RuntimeRelationship and CodificationAssociation. Collection and record continuations are API paging tokens. The feature introduces no shared domain terms.

## Retired behaviours

#### B6 — Entity and relationship detail expose all contributions in pages · P1

**Given** an entity with 123 active KnowledgeAnnotations and a published relationship with 123 active RuntimeRelationships linked through a CodificationAssociation, **when** a reader opens each detail and follows the corresponding contribution continuation, **then** each collection returns pages of 50, 50 and 23 entries in existing contribution-ID order. All 123 entries appear once with their existing content and provenance. The final page has no continuation. Detail for a collection with zero entries returns an empty collection.

Retired because fixed-size pages can exceed the deployed response limit for stored contributions. Replaced by B10 and B12.

#### B7 — Graph path continuation and contribution continuation work independently · P1

**Given** a graph query whose first TraversalPage reaches the same heavily annotated entity or codified relationship through several paths, **when** the reader continues the graph walk and the attached collection, **then** graph paths and endpoint context follow the existing traversal semantics and ordering. Each attached collection presents its first page and its own continuation when more entries exist. Following that continuation returns the remaining contributions in the same order as detail, without advancing the graph walk.

Retired because several first pages can exceed the graph response limit in aggregate. Replaced by B11.
