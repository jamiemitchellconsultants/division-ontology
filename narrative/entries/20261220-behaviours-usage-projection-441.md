---
date: 2026-12-20
slug: behaviours-usage-projection-441
title: "Behaviours: usage projection (#441)"
summary: "The projection is written on every build, even for a division with no sources."
kind: product
status: accepted
sequence: 2026-12-20T16:52:31.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/450; merge commit 334a234a11ec6c3d5668c3cf7afb97133343aff3"
---

## Context

Feature #441's vision (merged in #448) commits the division to publishing usage evidence for confluence-ontology-import's division evidence export, opt-in per source and direct assertions only. Before the format can be designed, the observable behaviour has to be fixed: which graph assertions count as usage, how consent works for registered and granted sources, what a reader sees for a source whose graph is missing, invalid, unconsented or carried stale, and what makes the file trustworthy and replayable.

## Decision

The projection is written on every build, even for a division with no sources. Usage is off by default; a registered source opts in through `sources.json` under steward approval, a granted source's owner opts in alone, and that consent covers every division the repository is granted to without making it invalid in older divisions. A record is a direct assertion whose subject or object is a system, component, dependency, deployment resource or decision, or a decision node with its own evidence; only evidence in covered areas is kept, each entry with a verified blob id and line count. An unavailable or invalid graph is listed with a status and never fails the build. A carried granted source is flagged stale and keeps its last published records. Output is byte-deterministic, checked for freshness and against a closed, versioned format, and names the catalog it belongs to by SHA-256. Rejected: projecting every assertion (code-level noise and size), failing the build on a bad graph (one source would block the division's catalog), resolving relationships against the master list (a consumer's job), and copying the projection beyond the division repository (wider than consent).

## Consequences

The architect must fix the format (field names, file name, ordering, documentation) in an ADR that confluence-ontology-import#112 depends on, and decide where a granted source records consent. Records exclude code-level evidence and anything outside covered areas, so a source can have a readable graph and few records; the left-out counts (B9) make that visible. Consent is per repository, not per division, and withdrawing it leaves earlier projections in git history.
