---
status: accepted
date: 2026-12-25
feature: 478
---

# 0067 — Build snapshots from the division repository alone

Feature: docs/features/publish-full-source-graphs/

## Context

A workspace snapshot must build with no access to any source (B11), with unchanged results (B12), with gaps for sources without a graph (B13), and without one uncovered citation stopping it (B14). Today `loadSnapshot` needs a verified checkout of every source, and the bundle carries each cited file whole in the `graphEvidence` role.

The runtime uses a `graphEvidence` file for three things only: it counts its lines, reads the cited lines by number, and reads the title and address in its front matter. It checks the object's own digest against the manifest, and never compares the file with the evidence's git blob id.

The C4 command line shares `loadSnapshot` and has the same dependency (#477).

## Decision

1. **`loadSnapshot` reads only the division repository.** At the catalog commit it reads `dist/catalog.json`, `sources.json`, `division.json` and `dist/graphs.nq`, and rebuilds the same in-memory graph the loader returns today. The structural validation in `src/c4/graph.mjs` is shared. The check against whole files happened when the graph was collected (ADR 0066).
2. **The bundle carries a line-preserving extract in place of each cited file.** It has the same number of lines as the source file. Every line that is cited, or that belongs to `pageHeader`, holds its original text, and every other line is empty. Line numbers, line counts and page metadata therefore work as they do now, and the bundle format and the runtime do not change.
3. **Graph status maps onto the existing bundle values.** `invalid` becomes `unavailable` in the manifest, with the reason in the graph's gap.
4. **Two gap codes are added to the published gaps the workspace already lists:** `evidence-uncovered`, naming the file, lines and area status, and `source-retired`, naming the last commit.
5. **The `graphTurtle` and `graphConfig` roles are dropped.** Nothing reads them, and the division commit pins the same content.
6. **The C4 command line uses the same loader.** `--checkout` is no longer needed for any command. It stays only to supply a file an architect has inspected that no claim cites (`--supplement`), and is then needed for that source alone. This answers #477.
7. **A division commit from before this feature is refused,** with a message to run the sync first, rather than producing a snapshot with every graph missing.

## Consequences

- Whoever deploys the workspace needs only a clone of the division repository. `workspace:publish` and the bundle command lose `--checkout`.
- Published bundles and running workspaces keep working. No database migration, image or API change is needed.
- An extract is not the source file. The documentation says so, so nobody checks one against a blob id.
- C4 views and impact now accept a graph with uncovered evidence, which ADR 0064 had them refuse. The gap makes it visible.
- `loadSnapshot` has one implementation. Tests that pass checkouts to it change to building a fixture division first.
- The upgrade order is: merge the template change, let one sync run, then publish a snapshot.

## Alternatives considered

- **A new bundle role holding only the cited lines.** States its meaning more plainly, but it changes the bundle reader, projection writer, evidence reader and offline engine, and they would have to keep reading old bundles too.
- **Keep both loaders, with checkouts for the C4 command line.** Smaller now, but it leaves two ways to build a snapshot that can disagree, and a command line that stops working once any source has gone.
- **Keep checkouts as a fallback.** Hides an incomplete division repository until the day a source disappears.
- **Publish a snapshot from an older commit with every graph shown as a gap.** Satisfies B13 literally, but would silently empty a working workspace.
