---
status: accepted
date: 2026-11-29
feature: 244
---

# 0037 — Store impact snapshots as an indexed projection

Feature: docs/features/bound-workspace-api-working-sets/

## Context

The legacy impact package combines graph and evidence data in one compressed row. API decompression and model construction grow with the whole snapshot. B1 and B2 require existing bundles and coherent snapshot reads. Replay and rollback require the derived data to be reproducible.

## Decision

The publisher derives an indexed, versioned PostgreSQL projection from verified bundle data. The keys include generation and snapshot. Store graph records and term memberships separately from evidence descriptors and content blocks. Publish the format and deterministic digest with the complete projection. Stage, repair and replay use the same writer. API reads pin a generation and snapshot in a repeatable-read transaction and cache immutable blocks by bytes.

## Consequences

The API receives jointly bounded reads with no bundle access. Publisher repair builds the new format for existing immutable bundles before API cutover. Readiness gates activation, and replay compares the projection digest on the same activated journal prefix. The existing package and its repair rules from decisions 0030 and 0036 govern the compatibility format during the rollback window. Retiring that format is a separate migration.

## Alternatives considered

- **Decompress the existing row as a stream on demand.** This reduces the decompression peak but still requires a sequential scan for individual lookups.
- **Load one complete snapshot under a smaller cache cap.** This saves memory at turnover but leaves lookup and cold-load memory proportional to the snapshot.
- **Use object storage for request-time evidence.** That adds per-request storage access and grants the API a wider data path.
