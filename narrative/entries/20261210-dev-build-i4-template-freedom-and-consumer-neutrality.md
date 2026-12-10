---
date: 2026-12-10
slug: dev-build-i4-template-freedom-and-consumer-neutrality
title: "[Dev] Build I4: template freedom and consumer neutrality"
summary: "- `init-division` rewrites the template namespace to the new division's namespace in `relationships/master-list.json` and `relationships/test-list.json`, alongside `core/ontology.ttl`. Empty or missing lists are left as they are."
kind: product
status: accepted
sequence: 2026-12-10T15:07:48.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/410; merge commit 92eb6b529fac54eac36ce99e297d572d103b5ec4"
---

## Context

The template ships a starter set of seven relationships and a test list, both with IRIs under the template's own namespace. A division made from the template needs those IRIs in its own namespace, or its lists fail their own checks (ADR 0054). Some divisions would rather start with no relationships at all. Separately, the list must stay usable by any consumer, so nothing in the repository may depend on one particular consuming tool.

## Decision

- `init-division` rewrites the template namespace to the new division's namespace in `relationships/master-list.json` and `relationships/test-list.json`, alongside `core/ontology.ttl`. Empty or missing lists are left as they are.
- A new optional `--empty-relationship-list` flag gives the division a real list with no entries and keeps the test list.
- `docs/agents-start-here.md` offers "Start with an empty relationship list" as an optional setup, with keeping the starter set as the declined default. It adds a check that both list files use the recorded namespace and pass `relationships check`, and says the initialisation is committed directly, not opened as a pull request (ADR 0055: that commit is checked head-only).
- A neutrality guard test fails if any file under `src`, `scripts`, `runtime`, `.github` or `test` names a particular consuming tool (B24).

## Consequences

A new division's lists pass their checks from the first commit, whichever starting point the founder picks. Code that depends on one particular consumer can no longer be added unnoticed. The README's `init-division` example is unchanged, because the flag is optional.
