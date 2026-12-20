---
date: 2026-12-20
slug: vision-usage-projection-441
title: "Vision: usage projection (#441)"
summary: "The division will publish a separate usage projection, read from each source's knowledge graph at the commit the division already pins, versioned and closed so that confluence-ontology-import's division evidence export…"
kind: product
status: accepted
sequence: 2026-12-20T16:28:37.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/448; merge commit 1cafbcc5e8909bd63aa7f586c1a9e7a10b105543"
---

## Context

Architecture catalog maintainers judge Preferred and Prohibited entries with no view of where the estate already uses a pattern or technology. Sources that join a division already publish knowledge graphs with file- and line-pinned evidence, but the division publishes only vocabulary, so the catalog's planned "division ontology instances feed the catalog" link (architecture-catalog-template#39) has nothing to read. Usage evidence exposes more than a source owner agreed to when their ontology was published: paths, line ranges, component and dependency names.

## Decision

The division will publish a separate usage projection, read from each source's knowledge graph at the commit the division already pins, versioned and closed so that confluence-ontology-import's division evidence export (confluence-ontology-import#112) can depend on it. Publication is opt-in per source and off by default, with the owner's confirmation. Only direct assertions are included. Each record carries enough provenance to be verified and replayed without reading the source, including each evidence file's content identity and line count, and each node's identifier and kind for later semantic matching. The existing catalog and N-Quads outputs are unchanged, and the work does not wait for #197 or #425. Rejected: a usage section in `dist/catalog.json` (forces every reader to a new schema), usage triples in `dist/combined.nq` (ties the work to #197), and publishing by default (exposes detail owners never agreed to).

## Consequences

Confluence-ontology-import#112 can start its architecture once this feature's format decision merges, and its build once this build merges. Evidence only appears for sources whose owners opt in, so real evidence arrives more slowly than the fixtures suggest. Inferred claims, topic mapping and fact-to-entry matching stay out of the division; they can follow as a new projection version or on the catalog side. Acceptance needs fixture repositories or a division copy, because the template's own source list is empty.
