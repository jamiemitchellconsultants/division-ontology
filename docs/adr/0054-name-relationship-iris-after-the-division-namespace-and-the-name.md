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

For a new entry, `iri` must equal the division namespace in `division.json` followed by the entry's `name`, for example `https://github.com/jamiemitchellconsultants/division-ontology#depends-on`. The check compares each existing entry with the base commit and never re-derives its IRI (B11). As B9 requires, every entry's IRI, current or retired, must be under the division's current namespace.

**Initialising a division.** `init-division` already replaces the template's namespace with the new division's namespace in `core/ontology.ttl`. It now does the same in `relationships/master-list.json` and `relationships/test-list.json`, so every starter and test entry is under the new namespace from the initialisation commit (ADR 0055 says how that commit is checked).

**Changing a live division's namespace** is not supported by this feature. B9 would fail for every existing entry, and B11 refuses rewriting their IRIs. A division that must change its namespace changes these rules itself, through its own reviewed pull request, as it may change any rule in its repository.

The check fails a new entry whose IRI equals the IRI of a term in `core/ontology.ttl`. A pull request that adds a core term whose IRI equals an entry's IRI fails the same check, because the check reads both files at the head commit.

## Consequences

- A reader can work out an entry's IRI from its name, but should still read `iri` instead of deriving it.
- A new division's starter entries carry its own IRIs, never the template's.
- The `iri` field duplicates information, but it keeps ADR 0032's reader working and makes the IRI visible in review.

## Alternatives considered

- **A sub-path such as `#relationship/depends-on`.** A `#` namespace cannot take a path segment cleanly, and core terms are already flat. Rejected.
- **Free choice of IRI under the namespace.** Two spellings of the same idea could pass review. Rejected.
