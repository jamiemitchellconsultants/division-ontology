---
feature: 244
slug: bound-workspace-api-working-sets
phase: po
---

# Bound workspace API working sets

## Problem

Analysts and graph readers need searches, traces and assessment previews to complete as the workspace grows. A small response can still require the service to load a whole impact snapshot, process every eligible edge at a heavily connected node or assemble evidence for every matching lead. General graph traversal already pages edges, but attached annotations and codifying contributions can grow independently. Semantic search returns a short list while its database query prepares full records for the eligible corpus. These costs make it hard for operators to say what workload fits the deployed service.

## Users

- **Impact analysts** who find leads, trace effects and cite evidence in assessments.
- **Workspace graph readers** who search by meaning and inspect relationships, annotations and codifying contributions.
- **Workspace operators** who need measured limits and predictable behaviour when snapshots change or data grows.

## Outcomes and measures

- **Predictable impact API memory.** Record peak process memory in the deployed API for cold loads, warm requests, snapshot switches, high-fan-out traces and five-trace depth-six previews. Start with the existing 10,000-node, 50,000-assertion reference fixture and vary snapshot size, node degree and evidence size independently. Verify that the working set stays within a documented budget with headroom under the existing 1 GiB AWS API allocation over the supported workload range.
- **Reliable impact results.** On pinned fixtures, compare lead order across pages, path order and IDs, reviewed crossings, evidence, gaps and assessment citations with the current results. Verify that traces still return up to 500 paths and report truncation when there is a 501st. Retain the existing reference targets of 2 seconds p95 for impact search, 5 seconds p95 for depth-four paths and 30 seconds for the maximum supported preview.
- **Complete access to graph contributions.** On a heavily annotated entity and a relationship with many codifying contributions, verify that readers can continue through all entries in stable order without omissions or duplicates and that the API stays within its budget. Keep the existing graph path ordering and continuation semantics.
- **Exact semantic search at larger corpus sizes.** Compare hit identity, order, scores and provenance on pinned queries at several corpus sizes. Measure database memory, temporary I/O and query time separately from the API process. Use the measurements to set and verify a documented database budget for the supported corpus range.

## Scope

- Issue #241, including snapshot loading and turnover, impact tracing, and the shared assessment validation used for preview, save and edit.
- Impact lead search, including the cost of broad queries, later pages and evidence associated with results.
- The annotation and codifying contribution collections returned by general traversal and the entity and relationship detail routes.
- Semantic search working-set costs in PostgreSQL and deployed measurements for the workloads above.

## Out of scope

- Raising the 500-path cap or adding a larger trace export, tracked in [#234](https://github.com/jamiemitchellconsultants/division-ontology/issues/234).
- Changes to matching and ranking rules, embedding models, reviewed crossing policy, evidence access or saved assessment meaning.
- Redesigning the primary pagination of inventory, contribution history, saved assessment lists or revision lists.

## Research

- [Issue #241](https://github.com/jamiemitchellconsultants/division-ontology/issues/241) records the two-model cache and the eager edge sort. The [feature #198 acceptance record](../generalise-impact-assessment/05-acceptance.md#results) reports 1,027 MiB of managed heap in the clean Mac test process and 752 MiB in an isolated run of the preview test. Deployed peak API memory remains unmeasured in that record.
- Impact search constructs and sorts matching leads before the route applies its 100-lead page. The engine resolves page evidence during candidate construction. [Impact route](../../../runtime/RuntimeKnowledge.Api/ImpactRoutes.cs#L59) and [candidate engine](../../../runtime/RuntimeKnowledge.Impact/Engine/Candidates.cs#L100)
- General traversal limits each page to 100 paths and examines at most 1,000 neighbour rows per request. Attached contribution reads load the complete matching lists. [Traversal bounds](../traversal-cursor-pagination/03-architecture.md) and [contribution reads](../../../runtime/RuntimeKnowledge.Store/Contributions.cs#L211)
- Semantic search caps results at 100 and materializes eligible rows with entity and annotation bodies ahead of its exact cosine ranking. [Search query](../../../runtime/RuntimeKnowledge.Store/Search.cs#L38) and [workspace architecture](../runtime-knowledge-workspace/03-architecture.md#embeddings-and-search)
