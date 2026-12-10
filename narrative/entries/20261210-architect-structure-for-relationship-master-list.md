---
date: 2026-12-10
slug: architect-structure-for-relationship-master-list
title: "[Architect] Structure for Relationship master list"
summary: "- [ADR 0053](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/relationship-master-list/architect/docs/adr/0053-publish-the-relationship-master-list-as-versioned-json-in-relationships.md): the list stays as…"
kind: product
status: accepted
sequence: 2026-12-10T11:29:36.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/398; merge commit 1f61785744686ca1ad0bf3d36b43f3a4f14702dd"
---

## Context

The behaviours (#396) left the list's location, format, IRI pattern, review machinery and declaration placement to the architect. Two constraints shaped the design. The #198 impact engine already reads `relationships/master-list.json` under ADR 0032. And fork pull requests must be judged without secrets, and without running the fork's own code with privileges. During this phase the user found a further problem with B6's original placement. Any unknown key in `.division-ontology.json` makes a granted source invalid in every division it is granted to, including divisions on older copies of the template.

## Decision

- [ADR 0053](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/relationship-master-list/architect/docs/adr/0053-publish-the-relationship-master-list-as-versioned-json-in-relationships.md): the list stays as authored JSON at `relationships/master-list.json`, `schemaVersion` 1 extended with optional fields. The test list is `relationships/test-list.json`. Neither is in `dist/`. This supersedes ADR 0032 and restates what still stands.
- [ADR 0054](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/relationship-master-list/architect/docs/adr/0054-name-relationship-iris-after-the-division-namespace-and-the-name.md): a new entry's IRI is the division namespace followed by its name.
- [ADR 0055](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/relationship-master-list/architect/docs/adr/0055-check-the-list-twice-untrusted-ci-for-feedback-trusted-merge-policy-to-merge.md): one dependency-free validator. It runs in CI for feedback, and in the trusted `merge-policy` for the authoritative verdict and steward approval. CODEOWNERS covers divisions before their automation setup.
- [ADR 0056](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/relationship-master-list/architect/docs/adr/0056-declare-relationship-names-in-sources-json-or-a-granted-sources-own-file.md): declarations go in `sources.json` for registered sources, or in a granted source's own `.division-relationships.json`, which the catalog sync never reads. The user decided this, and B6 was edited in place without pushback.
- [ADR 0057](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/relationship-master-list/architect/docs/adr/0057-resolve-relationships-and-report-retired-ones-in-the-impact-engine.md): resolution, and the `retired-relationship` and `invalid-relationship-declaration` gaps, live only in the .NET impact engine.

Rejected: the list in `dist/` or in `core/ontology.ttl`, a new format version, CI-only checks, running candidate code in `pull_request_target`, a key in `.division-ontology.json`, and resolving in Node by rewriting claims.

## Consequences

Nothing new is deployed, and `dist/catalog.json` is unchanged for every input. Consumers outside this repository implement the documented resolution rule; this engine is a reference, not a dependency. Impact models stored before this feature lack the new lookups, so the developer must derive them when a model loads or rebuild it, because there is no model version. New divisions keep the starter set unless their founder accepts the new optional setup for an empty list.

---

AI-Fingerprint: sha256:9da6e7d80d6a

🤖 Generated with [Claude Code](https://claude.com/claude-code)
