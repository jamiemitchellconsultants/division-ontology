---
status: accepted
date: 2026-12-25
feature: 478
---

# 0068 — Retire sources by a list in `sources.json`

Feature: docs/features/publish-full-source-graphs/

## Context

A steward must be able to retire a registered or granted source, whether or not it can still be read, and undo it later (B15). Its last imported data must survive (B16). Granted sources have no `sources.json` entry, and registered sources are not carried forward today: one that cannot be read fails the build (ADR 0012). Changes to `sources.json` already need steward approval.

## Decision

`sources.json` may hold a top-level `retired` list of source ids:

```json
{ "sources": [ … ], "retired": ["owner/name"] }
```

- For a listed source, the build, check and sync do not read its repository. They carry its last published ontology, graph, cited lines, graph status and usage entry from the committed `dist/`, at the last published commit. This extends the carry that granted sources have (ADR 0011).
- A registered source keeps its `sources` entry, so its namespace stays reserved and its links file stays in force.
- The catalog marks the source `retired: true`, and a granted source's import status row says `retired`. `stale` stays false.
- The build fails, naming the id, when a listed id has no published version or is listed twice.
- Removing the id un-retires the source, and the next build reads it as usual.

## Consequences

- One place and one approval rule cover both kinds of source.
- A deleted registered source is fixed by one reviewed line, and its knowledge stays.
- `readPublishedState` must return registered sources as well as granted ones.
- Rolling `dist/` back rolls a retired source's data back too, as for stale sources.
- A division on an older template copy ignores the list, because `loadSources` reads only `sources`.

## Alternatives considered

- **`"retired": true` on the source's entry.** Reads well for registered sources, but granted sources have no entry.
- **A separate `retired.json`.** Works for both, but it needs its own place in the merge policy and code owners.
- **Carry a registered source automatically when it cannot be read.** Needs no steward, but a wrong URL or a brief outage would silently freeze a source, which is why ADR 0012 keeps registered sources strict.
