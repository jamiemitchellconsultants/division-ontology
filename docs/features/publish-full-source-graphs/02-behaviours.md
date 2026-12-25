---
feature: 478
slug: publish-full-source-graphs
phase: analyst
sources: [01-vision.md]
---

# Publish full source graphs — behaviours

[Feature #478](https://github.com/jamiemitchellconsultants/division-ontology/issues/478) · [Analyst Behaviours #480](https://github.com/jamiemitchellconsultants/division-ontology/issues/480)

A source's graph is imported the way its ontology is imported today. The behaviours below say what that means for a graph, and where it has to differ. They follow the five outcomes in the [vision](01-vision.md). Behaviours of other features are named `<slug>#B<n>`; they carry on unchanged unless a behaviour here says otherwise.

The **division repository** is the repository a division made from this template. The vision calls it the built repository.

A **CollectedGraph** is the division repository's copy of one source's knowledge graph, taken at the commit the published catalog pins for that source. It holds every node, every direct and inferred assertion, every evidence record and all coverage the source's graph states, together with the **cited text**: the lines each evidence record cites, and the title and address of an exported page it cites (U1). It never holds the rest of a file.

A **CollectedGraphStatus** says, for each source, whether its graph is `available`, `unavailable` or `invalid`, with a reason unless it is `available`.

A **RetiredSource** is a source a steward has marked as retired. The division no longer reads it, and keeps its last imported data. A **stale** source is a granted source carried at its last published version because its import failed or its access was removed (`one-action-source-onboarding#B11`, `#B14`).

A **snapshot** is the workspace baseline built from one division commit.

## Behaviours

### Outcome 1 — The built repository holds everything a source's graph says

#### B1 — The graph is imported with the ontology (P1)

**Given** a registered or granted source whose knowledge graph is enabled and valid at the pinned commit, **when** the division build runs, **then** the division repository holds its CollectedGraph, with exactly the statements of the source's graph. No setting is needed beyond the source's registration or grant.

- The CollectedGraph and the source's ontology always come from the same commit.
- An inferred assertion stays marked as inferred.

#### B2 — Cited text comes with the graph (P1)

**Given** a CollectedGraph, **when** a reader follows any of its evidence records, **then** the cited lines can be read in the division repository, exactly as they are in the source file at the pinned commit, with the file's path, line range and git blob id. For an exported page, its title and address can be read too.

- No other content of the file is collected.
- The build verifies every blob id and line range against the whole source file before it takes the lines. If any is wrong, the graph is invalid (B18). Afterwards the blob id still identifies the file, so it can be matched to any surviving copy.

#### B3 — Evidence outside covered areas is kept and marked (P1)

**Given** a source whose graph has evidence in areas it marks `unknown` or `excluded`, or in no area at all, **when** the build runs, **then** that evidence, the assertions it supports and its cited text are all collected, and a query can tell each such evidence record from one in a covered area, with the area's status.

#### B4 — Graph statements have clear provenance (P1)

**Given** a division repository with several sources, **when** a query reads any collected statement, **then** it can tell which source and commit it came from, and whether it is part of the source's ontology, part of its graph, or added by the division, such as the mark in B3.

- Existing queries for a source's ontology statements return what they returned before this feature.

#### B5 — Collecting a graph creates no shared meaning (P1)

**Given** a source whose node denotes a term, or has the same label as a node or term elsewhere, **when** its graph is collected, **then** no link, equivalence or shared term is created or changed. A denotation is published as the source's own claim.

### Outcome 2 — Questions can be answered from a clone alone

#### B6 — Questions about one source are answered (P1)

**Given** a clone of a division repository built from the linked test sources (U7), with no network access and no source checkout, **when** standard SPARQL 1.1 queries ask the questions below, **then** each returns exactly the expected answer.

| # | Question | Expected answer |
| --- | --- | --- |
| 1 | What does Ecommerce's Checkout service communicate with, and what text supports each claim? | Orders database, Payment gateway, Order event publisher, Email and SMS provider, each with the cited lines that support it, which can be read in the clone |
| 2 | Which Warehouse decisions are accepted, and what do they apply to? | ADR 0001 and ADR 0002: Warehouse service. ADR 0003: Carrier integration adapter |
| 3 | Which claims in any source are inferred, and on what evidence? | Accounting: Month-end close to Revenue recognition. Ecommerce: Storefront API to Address lookup service, and Refund handling to Accounting ledger. Warehouse: Returns receiving to Accounting. Each with its evidence |
| 4 | Which areas does each source mark as unknown or excluded? | Unknown: `src/accounting/legacy_vat/**` (Accounting), `src/legacy/**` (Ecommerce), `scripts/**` (Warehouse). Excluded: `private/**` in all three |

#### B7 — Questions across sources are answered through reviewed links (P1)

**Given** the same clone, in which nodes in all three sources denote their own source's `Order` term, and reviewed links connect Ecommerce's and Warehouse's `Order` to the shared term `BusinessOrder`, but not Accounting's, **when** standard SPARQL 1.1 queries ask the questions below, **then** each returns exactly the expected answer.

| # | Question | Expected answer |
| --- | --- | --- |
| 5 | Which sources have something that denotes `BusinessOrder`, or a term linked to it? | Ecommerce and Warehouse, with the denoting nodes. Accounting is absent, although its term has the same label |
| 6 | What does each of those sources claim about those nodes, with the supporting text? | Every assertion that names one of those nodes, attributed to its source, with the cited lines that support it |

#### B8 — The collected data is documented (P2)

**Given** a skilled user with a clone, **when** they read the documentation, **then** it says where the graphs, cited text and statuses are, how to tell the kinds of statement in B4 apart, and gives the six queries ready to run.

#### B9 — The build is repeatable and the check catches a stale copy (P1)

**Given** the same inputs, **when** the build runs twice, on any supported operating system, **then** everything it writes for CollectedGraphs is byte-identical. **When** what is committed differs from what the build would write, **then** the division check fails and names what is stale. Both are as for the catalog today.

#### B10 — Graph changes sync and merge automatically (P1)

**Given** a source whose new commit changes its graph or cited text, **when** the scheduled or manual sync runs, **then** its generated-only pull request carries the change with the catalog, and stays eligible for automatic merge when a trusted fresh build matches it. A graph or cited-text change is never by itself a reason for steward review.

### Outcome 3 — The workspace deploys from the built repository alone

#### B11 — A snapshot needs only the division repository (P1)

**Given** a checkout of a division repository, with no source checkout, no source credentials and no network access to any source, **when** a workspace snapshot is built and published from it, **then** the snapshot activates.

#### B12 — Workspace results are unchanged (P1)

**Given** a division whose sources are all readable and have only covered evidence, **when** a snapshot built from the division repository is compared with one built from source checkouts by the release before this feature, **then** search, exploration, traversal, cited text, exported page titles and addresses, relationship resolution, C4 views and impact results are the same.

- The lines a steward-reviewed C4 binding cites are collected too, even when the source's own graph does not cite them, because C4 views need them (U2).

#### B13 — A source without a graph appears as a gap (P1)

**Given** a division in which some source's CollectedGraphStatus is not `available`, **when** a snapshot is built, **then** it activates with that source's ontology, and the workspace shows its graph as unavailable. A C4 mapping or binding that needs that graph is reported as a gap.

#### B14 — Marked evidence does not stop a snapshot (P1)

**Given** a CollectedGraph with evidence outside covered areas, **when** a snapshot is built, **then** it activates with that source's full graph, and the workspace reports the uncovered evidence as a coverage gap. Today one such citation stops the whole snapshot.

### Outcome 4 — Knowledge outlasts its source

#### B15 — A steward can retire a source (P1)

**Given** a registered or granted source with a published version, whether or not it can still be read, **when** a steward-reviewed change marks it as retired, **then** the build passes without reading the source, its last imported ontology, graph, cited text, reviewed links and usage records stay as they were, and the catalog and the workspace show it as retired at its last commit.

- It stays that way until a steward un-retires it, after which it is imported like any other source.

#### B16 — Answers survive the source (P1)

**Given** the division in B7, **when** Warehouse is retired and its repository deleted, **then** the build and check pass, the six questions return the same answers, and a new snapshot built from the division repository activates.

#### B17 — A stale source keeps its graph (P1)

**Given** a granted source with a CollectedGraph, **when** its import fails or its access is removed, **then** its graph and cited text are carried unchanged with its ontology, at the same last published commit, and marked stale.

### Outcome 5 — A graph problem stays contained and visible

#### B18 — A missing or broken graph never blocks an ontology (P1)

**Given** a source with a valid ontology, **when** its graph is not enabled, is absent at the pinned commit, or fails validation, **then** its ontology is imported at that commit, no graph is collected for it, and every other source is unaffected. Its status is `unavailable` (not enabled or absent) or `invalid` (fails validation), with the reason.

- No earlier graph stands in for it. The next build after the graph is fixed collects it again.
- A failure to read git, the network or the disk fails the build and leaves the published state as it was, as today.

#### B19 — Every source shows its graph status (P1)

**Given** any division, **when** a reader opens the catalog, in its readable or its machine-readable form, **then** every source, registered or granted, is listed with its CollectedGraphStatus and, unless it is `available`, the reason.

## Quality attributes

| Id | Statement and measure | Serves |
| --- | --- | --- |
| Q1 | **Nothing lost.** For every test source with a graph, the statements of the source's graph and of its CollectedGraph, excluding the division's own marks, are equal as RDF graphs, and the cited text of every evidence record equals those lines of the source file. Checked for every statement and record, not a sample. | Outcomes 1, 4 |
| Q2 | **Isolation.** The tests for B6, B7, B11 and B16 run with source repositories absent and network access to them blocked, and fail if anything tries to reach one. | Outcomes 2, 3, 4 |
| Q3 | **No regression.** For the same inputs, `dist/usage.json` keeps its format and records, and every source's ontology statements, the core and the reviewed links are the same as before this feature. | All |

## Uncertainties

The user settled U1, U3 to U8 and U13 on 25 December 2026. The rest are the analyst's calls or deferrals, and the user can overturn any of them in review.

| Id | Question | Decision or deferral |
| --- | --- | --- |
| U1 | Is only each cited line collected, or the whole cited file? | **User:** only the cited lines (B2). An exported page's title and address come with them, because the workspace shows them and they are outside the cited lines. |
| U2 | A C4 binding can cite lines that the source's graph does not. Are they collected? | **Analyst's call:** yes, because C4 views need them (B12). |
| U3 | Can graph and cited-text changes merge without a steward? | **User:** yes, under today's rules. Retiring and un-retiring are steward-reviewed changes (B10, B15). |
| U4 | What happens to evidence outside covered areas? | **User:** it is all collected, including text from excluded areas, and marked (B3). |
| U5 | How does retirement work? | **User:** the sync skips a retired source until a steward un-retires it, and its links stay (B15). |
| U6 | What happens to the graph when a source is stale, or when only its graph breaks? | **User:** a stale source keeps its graph with its ontology (B17). A broken graph is shown as invalid, and no older one stands in for it (B18). |
| U7 | What are the fixed questions and their data? | **User:** the six in B6 and B7, on a linked version of the demo sources. The current demo has no denotations or reviewed links, and stays as it is. |
| U8 | Does collecting a graph need its own consent, withdrawal rule or size limit? | **User:** no. The team that owns the division repository usually owns its sources too, and source data is patchy. Graph import follows ontology import. |
| U9 | Does UsageConsent change? | **Analyst's call:** no. It still governs only `dist/usage.json`. |
| U10 | How does `dist/usage.json` show a retired source, when its format cannot change? | **Analyst's call:** its last entry is carried unchanged (B15). The catalog is where a reader sees that it is retired. |
| U11 | Does the C4 command line also read the division repository? | **Deferred to #477.** It still needs a checkout of every source, so it cannot run on a division with a source that has gone. The architect may bring it in if sharing the loader makes that simpler. |
| U12 | Where are the graphs, cited text and retirement recorded, and in what format? | **Deferred to the architect.** Constraints: B4, B9 and Q3. |
| U13 | Does the catalog also show each graph's counts and coverage? | **User:** no, only its status and reason (B19). Counts and coverage can be queried from the graph itself. |

## Terms

This feature adds these shared ontology terms to `core/ontology.ttl`. They are defined at the top of this page:

- **CollectedGraph**;
- **CollectedGraphStatus**: `available`, `unavailable` or `invalid`, with stale and retired as separate flags;
- **RetiredSource**.

It reuses the kinds, bases, evidence roles, coverage statuses and design statuses of the Ontology Kit graph schema.
