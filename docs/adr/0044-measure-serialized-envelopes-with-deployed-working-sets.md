---
status: accepted
date: 2026-11-29
feature: 244
supersedes: [0041]
---

# 0044 — Measure serialized envelopes with deployed working sets

Feature: docs/features/bound-workspace-api-working-sets/

## Context

Q1 measures peak memory per deployed API instance, Q3 measures PostgreSQL separately, and Q5 adds a transport limit on complete contribution responses. A successful small-page test and a managed heap measurement cannot establish that the largest qualified responses fit.

## Decision

Keep pinned baseline and candidate runs with the existing deployment allocation, timeout and concurrency. Capture Lambda invocation IDs and execution-environment peaks for Q1, and database peak above idle, temporary I/O and query p95 for Q3. Establish the database memory budget before the candidate run. For Q5, measure the actual serialized Lambda response including headers, escaped body and integration wrapper.

Cover both size-limited and count-limited detail pages, traversal with repeated and distinct owners, a deferred collection with a start cursor, and interrupted and resumed reads of an oversized record. Record sizes, request outcomes, cursor progress and parity digests with fixture identity.

## Consequences

Acceptance can distinguish API memory, database work and transport bytes. Local and home-lab tests can prove the envelope calculation and record parity. Deployed Lambda measurements establish the Q5 pass. Diagnostics retain size and parity metadata while contribution reads remain authenticated.

## Alternatives considered

- **Measure the decoded API body.** It misses part of the transport size.
- **Run only the response-envelope suite.** It leaves the separate API and database working-set ceilings unverified.
