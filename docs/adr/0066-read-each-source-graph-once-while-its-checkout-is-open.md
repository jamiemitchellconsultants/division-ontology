---
status: accepted
date: 2026-12-25
feature: 478
---

# 0066 — Read each source graph once, while its checkout is open

Feature: docs/features/publish-full-source-graphs/

## Context

A graph must come from the same commit as its ontology with no extra setting (B1), its evidence must be verified against whole files that are not kept (B2), uncovered evidence must be kept and marked (B3), and a missing or broken graph must not stop anything else (B18). ADR 0062 already reads graphs for the usage projection while each checkout is open. `loadSourceGraph` verifies every blob id and line range, and can already accept uncovered evidence (ADR 0064).

A C4 binding cites lines in a source file that the source's own graph may not cite, and the snapshot can no longer go back for them (B12, U2).

## Decision

1. **One load, two users.** A new `src/collected-graphs.mjs` loads each source's graph once from the open checkout, with uncovered evidence allowed, and returns its statements, verified graph, cited lines and status. The usage projector takes that loaded graph instead of loading it again. Usage consent still decides whether anything reaches `dist/usage.json`.
2. **Registered and granted sources take the same path.** It runs beside the ontology read for each, inside the checkout's existing scope. The graph is found through the source's `ontology.config.json`, so `.division-ontology.json` does not change and older divisions are unaffected.
3. **Content problems become status.** A graph that is not enabled is `unavailable` with `graph-not-enabled`; one absent at the commit is `unavailable` with `graph-absent`; one that fails validation is `invalid` with `graph-invalid` and the loader's message, shortened and cleaned as import status details are. A git or file system failure fails the build, as ADR 0011 requires.
4. **Lines are taken only after verification,** from the bytes whose blob id was checked.
5. **Binding evidence is collected with its source.** The build reads `c4/bindings.json` and, for each binding whose identity evidence is in the open source, verifies and collects those lines. Evidence that does not verify is left out and noted in the build log, and the snapshot reports the binding as stale, as today.
6. **A stale source is carried from the committed `dist/`,** graph and cited lines included, as its ontology is. If it was last published before this feature, its status is `unavailable` with `graph-not-collected`.

## Consequences

- No source is cloned or parsed twice.
- `verifyRefresh` must copy `c4/` into its build root, because the bindings are now a build input.
- A new binding takes effect in a snapshot after the next sync has collected its lines. Until then it is reported as stale.
- A binding added after a source is retired cannot cite new lines in it.
- Graph changes merge automatically without a policy change. The refresh classifier looks at the catalog and `dist/combined.nq`, and graph statements are in neither.

## Alternatives considered

- **A separate collection pass.** Cleaner to read, but it clones every source again and could see a different commit.
- **Fail the build when a registered source's graph is invalid,** as for its ontology. Consistent, but B18 settled that a graph never blocks an ontology.
- **Keep binding evidence out, and drop the check at snapshot time.** Simpler, but a binding's proof would no longer be verified anywhere.
