---
status: accepted
date: 2026-11-29
feature: 244
---

# 0038 — Read impact edges and evidence in bounded windows

Feature: docs/features/bound-workspace-api-working-sets/

## Context

B3–B5 require deterministic impact results and assessments that can cite the same paths in the API and CLI. Evidence for a result and diagnostics about skipped or unseen candidates have different scopes. Q1 requires bounded intermediate memory for wide nodes and broad searches.

## Decision

Keep matching, traversal, equivalence rules, evidence interpretation and freezing in the shared .NET engine. Read compact records through the snapshot reader and attach evidence when assembling returned leads or paths. Match current ordinal comparisons, original tie order and canonical path serialization. Preserve all required diagnostics through separate exact reductions, with a bounded in-memory allocation and request-local spill for larger intermediates. For an assessment, carry forward only cited paths, trace membership and the diagnostics the freeze requires.

## Consequences

The API and CLI can share result parity fixtures. The engine may read diagnostic descriptors for edges or leads that produce no returned result. Budget the time and spill footprint of these reductions as well as memory. Use one result assembly path per operation so intermediate representation copies do not multiply the response footprint.

## Alternatives considered

- **Run the impact rules in database queries.** It adds a second interpretation of crossings, ties, evidence and path IDs for the offline CLI.
- **Compute diagnostics only from returned records.** It changes existing trace and search gaps.
- **Eagerly expand every possible crossing in the publisher.** A shared term with many denoting nodes would grow storage with the product of those memberships.
