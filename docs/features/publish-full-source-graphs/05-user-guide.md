---
feature: 478
slug: publish-full-source-graphs
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Publish full source graphs: user guide

**Feature:** [#478](https://github.com/jamiemitchellconsultants/division-ontology/issues/478)

A division repository now holds what each source knows as well as its vocabulary: what depends on what, what was decided, and the lines that support each claim. This guide is for the three kinds of people who use it. [Source graphs in the division repository](../../source-graphs.md) is the reference.

## Division stewards

### See what was collected (B1, B17, B18, B19)

Every registered or granted source has its graph collected along with its ontology, at the same commit. There is nothing to turn on in the division.

Open `dist/catalog.md` and look at **Sources**. Each source has a state and a graph status:

| State | Meaning |
| --- | --- |
| `current` | Read at the latest sync |
| `stale` | A granted source that could not be read. It keeps its last ontology and graph. |
| `retired` | Kept on purpose, and no longer read |

A graph is `available`, `unavailable` or `invalid`, with the reason. A missing or broken graph never stops the source's ontology, or any other source.

### Review graph changes (B9, B10)

You do not need to. A graph change arrives in the sync's pull request and merges by itself once a fresh build matches it. You still review what you always did: the source list, the core, and links.

### Keep a source after it has gone (B15, B16)

Add its id to `sources.json` and approve the change:

```json
{ "sources": [ … ], "retired": ["owner/name"] }
```

Keep its own entry and links file. Everything last published from it stays: its ontology, graph, cited lines, links and usage. It can be read or already deleted; either works. Remove the id to bring it back.

Retire a source while it is still published. A source that never reached `dist/` has nothing to keep.

### Publish the workspace (B11, B13, B14)

Clone the division repository and run:

```bash
npm run workspace:publish -- --division-root /absolute/path/to/clone --registry-commit <sha>
```

You need no source checkouts. A source with a broken graph, or a claim that cites lines outside the covered areas, no longer stops the snapshot. It is published with a gap that says what is missing.

## Skilled readers of the repository

### Ask questions from a clone (B4, B6, B7, B8)

Load `dist/combined.nq` and `dist/graphs.nq` into any SPARQL 1.1 tool. Start from the [six queries](../../source-graphs.md#queries), and replace the names with your own.

The named graph tells you where a statement came from: the shared core, a source's ontology, a source's graph, or something the division added.

### Read the evidence (B2, B3)

Every evidence record has its cited lines in `citedText`. The path, line range and blob id are there too, so you can match the lines to any surviving copy of the file. Only the cited lines are kept, with the title and address of an exported page.

`coverageStatus` says whether the lines are in an area the source covers. Treat a claim that rests on `unknown` or `excluded` lines with more care.

### Join sources with care (B5)

A node's `denotes` is the source's own claim. Two sources mean the same thing only when a reviewed link says so, even if their labels match. Query 5 shows how to follow the links.

## Workspace users and architects

### What changes in the workspace (B12, B13, B14, B15)

Search, exploration, cited text, page titles and impact results work as before. **Coverage gaps** can show two new kinds:

| Gap | Meaning |
| --- | --- |
| `evidence-uncovered` | A claim cites lines in an area the source marks as unknown or excluded. The gap names the file and lines. |
| `source-retired` | The source is kept as it was at the commit shown, and will not be updated. |

`graph-unavailable` now also covers a source whose graph is invalid, with the reason.

### Run the C4 commands (B11, B12)

Leave out `--checkout`: the commands read the division repository alone. The exception is a file you inspected yourself. To name one with `--supplement`, pass `--checkout` for that file's source.
