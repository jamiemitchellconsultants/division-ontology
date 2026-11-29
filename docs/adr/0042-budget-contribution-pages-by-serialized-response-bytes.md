---
status: accepted
date: 2026-11-29
feature: 244
supersedes: [0039]
---

# 0042 — Budget contribution pages by serialized response bytes

Feature: docs/features/bound-workspace-api-working-sets/

## Context

B8 and B10–B11 require independent, ordered contribution continuations. Two valid owner pages can exhaust the buffered response even when each owner is represented once. Q5 sets a 5 MiB limit on the full serialized envelope for the qualification cases.

## Decision

Use indexed keyset reads for up to 51 active descriptors per owner. A shared API writer takes up to 50 entries within one 5 MiB envelope, accounting for the body, proxy escaping, wrapper, headers and continuation fields. It stages one candidate at a time. When a record fits a fresh page, end a short page before the record. For a record that cannot fit by itself, emit its compact open reference using ADR 0043.

Repeated graph owners share one collection page. Reserve the path, endpoint and cursor metadata first, then allocate the remaining bytes across the distinct owners in deterministic response order. A deferred owner gets a start cursor. Collection cursors are scoped to the target, kind, generation, snapshot and journal head, with a position after the last emitted entry.

## Consequences

Small records can fill all 50 slots. Large records or several owners can lead to short pages without omissions. The last emitted key or start position carries continuation independently of graph traversal. The Lambda adapter verifies serialized output and the Web client follows the collection's own cursor. U11 keeps graph base data sizing under the existing traversal policy.

## Alternatives considered

- **Keep fixed pages with a lower record count.** A count cannot bound byte length when stored record sizes vary.
- **Apply a separate byte budget to each graph owner.** The combined response can still exceed its envelope.
- **Estimate from unescaped body length alone.** This misses proxy escaping, headers and cursor overhead.
