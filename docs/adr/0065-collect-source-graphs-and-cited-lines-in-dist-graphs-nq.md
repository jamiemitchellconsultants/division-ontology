---
status: accepted
date: 2026-12-25
feature: 478
---

# 0065 — Collect source graphs and cited lines in `dist/graphs.nq`

Feature: docs/features/publish-full-source-graphs/

## Context

The division repository must hold each source's whole graph and the lines its claims cite (B1, B2), let a query tell ontology, graph and division statements apart (B4), leave existing ontology queries unchanged (B4, Q3), and be repeatable and checked like the catalog (B9). Size is not a constraint (U8). `dist/combined.nq` already holds each source's ontology in a named graph, and the merge policy, the stale carry and consumers all read it.

## Decision

Add one generated file, `dist/graphs.nq`, beside `dist/combined.nq`. For each source whose graph is `available` it has two named graphs:

- **`urn:division-ontology:source-graph:<encoded id>:<commit>`** holds exactly the statements of the source's graph files at that commit, except the Ontology Kit's bundled `graph-schema.ttl`, which describes the format and is not the source's claim.
- **`urn:division-ontology:cited:<encoded id>:<commit>`** holds what the division adds. Its predicates are in `urn:division-ontology:term:`:
  - on each evidence record: `citedText`, the cited lines exactly as in the file, and `coverageStatus`, which is `covered`, `unknown` or `excluded`;
  - on each cited file: `path`, `blobId`, `lineCount` and, for an exported page, `pageHeader`: its front matter with every line except `title` and `confluence_url` left empty;
  - on the source: its evidence selectors and, for a granted source, its relationship name declaration, which snapshots need (ADR 0067);
  - for each C4 binding whose identity evidence is in this source: a record with its path, line range, blob id and `citedText` (ADR 0066).

`<encoded id>` and the serialisation are those of `dist/combined.nq`. Blank nodes get labels derived from the source, the file and their order in it, so two files cannot collide and the bytes repeat.

`dist/catalog.json` gains, on each source, `graph` with a `status` and a `reason` (a code and a short detail, or `null`), and `retired`. `dist/catalog.md` shows the same. No counts or coverage are added (U13).

## Consequences

- `dist/combined.nq` does not change, so existing queries and the linked-concept drift check see what they saw before.
- N-Quads has no relative addresses, so those in a graph file are resolved against the source's namespace, as its ontology's are. A graph with an address or language tag that other RDF tools refuse is `invalid`, because one such statement would make the file unreadable for every source.
- A user who wants graphs and vocabulary together loads both files. The documentation and its six queries do so.
- `dist/graphs.nq` joins the fixed list of generated files, so writing, checking, syncing and fresh-build verification cover it with no new mechanism.
- The page title and address can be read in `pageHeader` as the source wrote them. The division does not parse them, so there is one parser, in the workspace.
- ADR 0030 holds excerpts inside the signed-in workspace and says the catalog build is untouched. Cited lines are now in the division repository too, for whoever can read it. The rest of ADR 0030 stands.
- Adding fields to `catalog.json` changes the commits of fixture divisions, which the C4 impact corpus records. The corpus has to be re-recorded once, and its results compared apart from those identities.

## Alternatives considered

- **More named graphs in `dist/combined.nq`.** One file, but a query over the whole file would start returning graph statements, and every existing reader would parse data it does not use.
- **One file per source.** Smaller diffs, but the generated file list would vary by division, and writing, checking and merging all rely on a fixed list. It can follow if volume ever justifies it.
- **Copy the source's Turtle and cited excerpts as files.** Keeps the source's own layout, but a query could not span sources without loading many files, and the marks and lines would need a second format.
- **Decode the page title and address into their own statements.** Easier to query, but it needs a second copy of the workspace's front matter rules, which could disagree with the first.
