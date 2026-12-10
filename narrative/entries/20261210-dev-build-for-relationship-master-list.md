---
date: 2026-12-10
slug: dev-build-for-relationship-master-list
title: "[Dev] Build for Relationship master list"
summary: "Build the plan in `docs/superpowers/plans/relationship-master-list/plan.md` as written, increment by increment. The validator `src/relationships.mjs` is the single source of the list rules."
kind: product
status: accepted
sequence: 2026-12-10T12:37:35.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/404; merge commit f679421a421934eeb7ee140eac56e2b996830cd5"
---

## Context

Source graph claims may use any relationship IRI today. The impact engine has no governed list of impact directions, and suppliers have no route to propose relationships. The vision, behaviours, architecture (ADRs 0053–0057) and plan for #387 are reviewed and merged.

## Decision

Build the plan in `docs/superpowers/plans/relationship-master-list/plan.md` as written, increment by increment. The validator `src/relationships.mjs` is the single source of the list rules. The repository publishes `relationships/master-list.json` (seven starter relationships) and `relationships/test-list.json`.

## Consequences

Pull requests gain a `relationships` CI job, and `npm run check` also checks the lists. Later increments add steward-governed merging of list changes, claim resolution in the impact engine, template initialisation and the consumer contract.
