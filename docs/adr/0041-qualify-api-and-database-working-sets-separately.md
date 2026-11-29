---
status: superseded
date: 2026-11-29
feature: 244
superseded-by: 0044
---

# 0041 — Qualify API and database working sets separately

Feature: docs/features/bound-workspace-api-working-sets/

## Context

Earlier acceptance measured the managed heap of the complete test process. Q1 applies an 800 MiB ceiling to each deployed API instance. Q3 applies a separate memory budget to PostgreSQL and compares temporary I/O and latency with the baseline.

## Decision

Run pinned baseline and candidate workloads with the existing deployed allocation, timeout and concurrency. The harness correlates API invocation reports and execution-environment high-water marks with cold, warm and turnover runs. On the same database configuration, run isolated semantic search comparisons, record the idle baseline and workload peak, and collect temporary bytes and query durations. Publish the numeric database budget before the candidate run.

## Consequences

Qualification distinguishes managed allocations, API process peaks and database cost. The record includes failures and response size alongside resource use so early termination cannot count as a pass. Local tests supply parity and diagnosis evidence. Deployed measurements establish the release limits.

## Alternatives considered

- **Use only local managed heap measurements.** They miss runtime allocation, response serialization and the database process.
- **Apply the API limit to the database as well.** It ignores the database deployment's available headroom and concurrent query behaviour.
