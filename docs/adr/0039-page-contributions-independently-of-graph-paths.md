---
status: superseded
date: 2026-11-29
feature: 244
superseded-by: 0042
---

# 0039 — Page contributions independently of graph paths

Feature: docs/features/bound-workspace-api-working-sets/

## Context

B6–B8 require complete ordered access to annotations and codifying contributions with a 50-entry first page and continuation. Traversal can touch the same entity or published relationship through several paths. The workspace already binds its graph cursor to the snapshot and journal view.

## Decision

Use contribution-ID keyset pages with a one-row lookahead. Index annotations by target and codifications by published relationship and contribution ID. Maintain the derived codification index in the database with contribution writes so every supported writer and replay maintains it. Use one repeatable-read workspace view for the graph response and all first pages. Add a read-authorised continuation operation for target, kind and cursor, bound to generation, snapshot and journal head.

Send each entity's annotation page in its existing entity context and each codifying page once per published relationship in traversal. Path steps already carry the relationship key. Detail responses include the relevant first page. Update the workspace client and API contract in the same release.

## Consequences

Repeated paths reuse the same collection fetch and representation. Graph and collection continuations remain independent. Clients that consume traversal codifications use the per-relationship collection. An unrelated contribution edit invalidates an outstanding collection cursor through the journal-head rule already used for traversal.

## Alternatives considered

- **Inline a full first page on every repeated step.** It repeats the same payload and can exhaust the response budget as the number of paths grows.
- **Reuse the graph cursor for contribution continuation.** It binds collection progress to path order and cannot continue independently from a detail view.
- **Invalidate only when the published entity's own contributions change.** It requires a new versioning rule across activation, replay and both collection types.
