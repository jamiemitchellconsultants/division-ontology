---
status: accepted
date: 2026-11-29
feature: 244
---

# 0040 — Rank semantic hits before fetching result bodies

Feature: docs/features/bound-workspace-api-working-sets/

## Context

The query materializes eligible vectors together with entity and annotation payloads before selecting at most 100 results. B9 requires the same exact scores, eligibility and tie order. Q3 measures the database cost separately from API memory.

## Decision

Apply the existing eligibility joins in PostgreSQL, compute exact cosine scores and rank narrow rows containing the identifiers and score. Apply the existing cutoff, job-ID tie order and requested limit. Fetch the selected entity, annotation and input payloads and emit the ordered results in the same repeatable-read transaction. Use the current search profile checks and index-pending calculation.

## Consequences

Large bodies are fetched for the winners. Exact scoring still examines the eligible embeddings. Inspect the deployed query plan and record peak memory, temporary I/O and latency at qualification concurrency before setting the operating budget.

## Alternatives considered

- **Use approximate nearest neighbours.** It can omit or reorder valid exact hits and changes the feature's answer semantics.
- **Rank batches in the API.** It moves vector data and scoring work into the API's tighter memory and latency envelope.
