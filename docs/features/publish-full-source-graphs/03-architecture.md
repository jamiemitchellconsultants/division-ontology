---
feature: 478
slug: publish-full-source-graphs
phase: architect
sources: [01-vision.md, 02-behaviours.md]
---

# Publish full source graphs — architecture

**Feature:** [#478](https://github.com/jamiemitchellconsultants/division-ontology/issues/478) · **Phase:** [#481, Architect structure](https://github.com/jamiemitchellconsultants/division-ontology/issues/481)

This design serves the [behaviours](02-behaviours.md) and the [vision](01-vision.md). ADRs 0065 to 0068 record its decisions.

The shape in one line: **the build writes one more generated file, `dist/graphs.nq`, while each source checkout is open, and snapshots are built from that file instead of from the sources.** Nothing new is deployed, and the workspace runtime does not change.

## Components

| Component | Responsibility | Behaviours |
| --- | --- | --- |
| **Graph collector** (new, `src/collected-graphs.mjs`) | For one open checkout and commit, loads the source's graph once, and returns its exact statements, its status and reason, the verified cited lines, page headers, coverage marks, and what a snapshot needs from the source's configuration. Collects the lines that C4 bindings cite in that source. Turns content problems into status, and lets git and file system failures fail the build. | B1, B2, B3, B5, B12, B18 |
| **Graph loader** (`src/c4/graph.mjs`, changed) | Splits into structural validation, shared by the collector and the snapshot loader, and verification of evidence against whole files, used only by the collector. Exposes the raw statements and verified file contents. | B1, B2, B3, B18 |
| **Collected graph format** (new, `src/collected-graph-format.mjs`) | The only place that knows the named graphs and terms of `dist/graphs.nq`. Writes statements with stable blank node labels and order, and reads one source back. | B1, B4, B9, B11, B17 |
| **Published state and carry** (`src/import-status.mjs`, `src/usage.mjs`, changed) | Reads the last published ontology, graph, cited lines, status and usage of any source from the committed `dist/`, and carries them for stale and retired sources. | B15, B16, B17 |
| **Source list** (`src/sources.mjs`, changed) | Reads and validates the `retired` list. | B15 |
| **Build command** (`src/cli.mjs`, `src/granted-sources.mjs`, `src/output.mjs`, changed) | Calls the collector for each registered and granted source beside the ontology read, skips retired sources, passes the loaded graph to the usage projector, and writes or checks `dist/graphs.nq` with the other generated files. | B1, B9, B15, B18 |
| **Catalog builder** (`src/catalog.mjs`, `src/output.mjs`, changed) | Adds each source's graph status, reason and retired flag to `catalog.json` and `catalog.md`. | B15, B19 |
| **Refresh verification** (`src/verify-refresh.mjs`, changed) | Rebuilds and compares `dist/graphs.nq` like the other generated files, with `c4/` as a build input. The classifier is unchanged, so graph changes merge automatically. | B9, B10 |
| **Snapshot loader** (`src/c4/snapshot.mjs`, `src/c4/registry.mjs`, changed) | Rebuilds every source's graph from the division repository at one commit. Checks binding evidence against the collected lines. | B11, B12, B13, B14, B16 |
| **Bundle writers** (`src/workspace/bundle.mjs`, `src/c4/impact-bundle.mjs`, changed) | Write a line-preserving extract for each cited file, and the `evidence-uncovered` and `source-retired` gaps. | B11, B12, B13, B14, B15 |
| **Commands** (`src/workspace/publish.mjs`, `src/workspace/bundle-cli.mjs`, `src/c4/cli.mjs`, changed) | Take a division checkout only. The C4 command line keeps `--checkout` just for an inspected file that no claim cites. | B11 |
| **Workspace runtime** (`runtime/`, unchanged) | Reads the same bundle format, and shows the new gap codes in its existing list of coverage gaps. | B11 to B15 |
| **Documentation** (new `docs/source-graphs.md`; `README.md`, `GOVERNANCE.md`, `AGENTS.md`, `docs/agents-start-here.md` and the workspace runbook, changed) | Where graphs, cited lines and statuses are, the terms, the six queries, retiring a source, the upgrade order, and that registering a source also publishes its graph and cited lines. | B8, B15 |
| **Linked test sources** (new profile in `test/fixtures/representative/`) | The demo sources with nodes that denote each source's `Order`, and reviewed links from Ecommerce's and Warehouse's to `BusinessOrder`. The existing profiles do not change. | B6, B7, B16, Q1, Q2 |

## Structure

```mermaid
flowchart LR
  subgraph build[npm run build / check / sync]
    R[Registered checkout] --> C[Graph collector]
    G[Granted checkout] --> C
    BD[c4/bindings.json] --> C
    C -->|loaded graph| U[Usage projector]
    C --> F[Collected graph format]
    P[Committed dist/] -->|stale and retired sources| F
    C -->|status| K[Catalog builder]
  end
  F --> GN[dist/graphs.nq]
  K --> CA[dist/catalog.json, catalog.md, combined.nq]
  U --> UJ[dist/usage.json]
  GN --> Q[SPARQL on a clone]
  CA --> Q
  GN --> S[Snapshot loader]
  CA --> S
  S --> B[Workspace bundle] --> W[Workspace runtime]
  S --> C4[C4 command line]
```

1. For each source that is not retired, the build reads the ontology as today, then the collector loads the graph from the same checkout and commit. The usage projector uses that loaded graph.
2. Stale and retired sources are carried from the committed `dist/`.
3. The build writes `dist/graphs.nq` with the other generated files. The sync proposes them together, and the merge policy checks them against a fresh build.
4. To publish the workspace, a steward runs `npm run workspace:publish -- --division-root <clone>`. The snapshot loader reads that clone at one commit, and the bundle goes to the workspace as today.

A query joins sources like this: a node's `denotes` leads from the source's graph in `dist/graphs.nq` to its term, and the reviewed links in `dist/combined.nq` lead from that term to the shared one.

Data lives only in git, and in the workspace's existing object store and database.

## Deployment and runtime

No new service, store, schedule, credential or cost.

| Environment | How it runs | What changes |
| --- | --- | --- |
| Local | `npm run build` and `npm run check`, on Node 20 or newer. | They also write or check `dist/graphs.nq`. |
| Scheduled sync and merge policy | GitHub Actions, as today. | Nothing in the workflows. |
| Built repository | A clone, queried with any SPARQL 1.1 tool. | Two files to load: `dist/combined.nq` and `dist/graphs.nq`. |
| Workspace: local, home lab, AWS | The existing images, database and object store. | Publishing needs only a clone of the division repository. No image, migration or infrastructure change. |

**Upgrading a division:** merge the template change, let one sync run and merge, then publish a snapshot. Until that sync, the running workspace carries on with its current snapshot.

**Architect's calls**, each of which the user can overturn in review:

- **A second file, not a bigger `combined.nq` (ADR 0065).** Existing queries and readers are untouched.
- **Cited files become extracts with the uncited lines left empty (ADR 0067).** This is what lets the runtime stay as it is.
- **The C4 command line moves to the division repository too, which answers #477 (ADR 0067).** One loader is less code than two, and the command line then survives a source going away.
- **Retirement is a list in `sources.json` (ADR 0068).** It covers both kinds of source, under the approval rule that file already has.
- **A retired source is shown in the workspace's existing gap list (ADR 0067).** A dedicated badge would need runtime and API changes.
- **Oxigraph runs the six queries in tests,** as a development dependency. It is an embedded SPARQL engine, so tests need no server or network. The queries are read from `docs/source-graphs.md`, so the documentation is what gets tested.

**Risk to plan for:** B12 is the largest piece of checking. The comparison needs a snapshot from the release before this feature, built from checkouts, kept as a fixture. The C4 impact corpus also records fixture division commits, which change when the catalog gains fields, so it is re-recorded once and compared apart from those identities.

## Traceability

| Id | Served by |
| --- | --- |
| B1 | Graph collector; graph loader; collected graph format |
| B2 | Graph loader (verification); graph collector (`citedText`, `pageHeader`) |
| B3 | Graph loader (uncovered evidence allowed); graph collector (`coverageStatus`) |
| B4 | Collected graph format (separate named graphs per source and commit); `dist/combined.nq` unchanged |
| B5 | Graph collector (copies statements only); links still come only from `links/` |
| B6 | `dist/graphs.nq`; linked test sources; Oxigraph test |
| B7 | `dist/graphs.nq` with reviewed links in `dist/combined.nq`; linked test sources; Oxigraph test |
| B8 | `docs/source-graphs.md` |
| B9 | Collected graph format (stable labels and order); build command's check; refresh verification |
| B10 | Scheduled sync; refresh verification; unchanged refresh classifier |
| B11 | Snapshot loader; bundle writers; commands |
| B12 | Bundle writers (extracts); graph collector (binding evidence, configuration); comparison with a snapshot from the earlier release |
| B13 | Snapshot loader (status to gap) |
| B14 | Snapshot loader; bundle writers (`evidence-uncovered`) |
| B15 | Source list; published state and carry; catalog builder; bundle writers (`source-retired`) |
| B16 | Published state and carry; snapshot loader; linked test sources |
| B17 | Published state and carry |
| B18 | Graph collector (status, not failure); build command |
| B19 | Catalog builder |
| Q1 | Test comparing each source's graph with its collected copy as RDF, and every cited line with its file |
| Q2 | Tests run with source repositories deleted and network access blocked |
| Q3 | Separate file; byte comparison of `combined.nq`, and of `usage.json` apart from the catalog digest it records |

## Decisions

- [ADR 0065 — Collect source graphs and cited lines in `dist/graphs.nq`](../../adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md)
- [ADR 0066 — Read each source graph once, while its checkout is open](../../adr/0066-read-each-source-graph-once-while-its-checkout-is-open.md)
- [ADR 0067 — Build snapshots from the division repository alone](../../adr/0067-build-snapshots-from-the-division-repository-alone.md)
- [ADR 0068 — Retire sources by a list in `sources.json`](../../adr/0068-retire-sources-by-a-list-in-sources-json.md)
