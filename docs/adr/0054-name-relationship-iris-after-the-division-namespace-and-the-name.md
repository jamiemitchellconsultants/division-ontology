---
status: accepted
date: 2026-12-10
feature: 387
---

# 0054 — A new relationship's IRI is the division namespace followed by its name

Feature: docs/features/relationship-master-list/

## Context

Every entry needs a stable IRI under the division's namespace that is unique and is never a core term's IRI (B9). The behaviours left the pattern to the architect (U12). Names are already unique ignoring case and are never reused (B9, B19).

## Decision

For a new entry, `iri` must equal the division namespace in `division.json` followed by the entry's `name`, for example `https://github.com/jamiemitchellconsultants/division-ontology#depends-on`. The check compares each existing entry with the base commit and never re-derives its IRI. If a division later changes its namespace, its existing entries keep their IRIs, and only new entries use the new namespace (B11).

The check fails a new entry whose IRI equals the IRI of a term in `core/ontology.ttl`. A pull request that adds a core term whose IRI equals an entry's IRI fails the same check, because the check reads both files at the head commit.

## Consequences

- A reader can work out an entry's IRI from its name, but should still read `iri` instead of deriving it.
- The `iri` field duplicates information, but it keeps ADR 0032's reader working and makes the IRI visible in review.

## Alternatives considered

- **A sub-path such as `#relationship/depends-on`.** A `#` namespace cannot take a path segment cleanly, and core terms are already flat. Rejected.
- **Free choice of IRI under the namespace.** Two spellings of the same idea could pass review. Rejected.
