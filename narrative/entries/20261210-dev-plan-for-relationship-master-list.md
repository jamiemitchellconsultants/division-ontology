---
date: 2026-12-10
slug: dev-plan-for-relationship-master-list
title: "[Dev] Plan for Relationship master list"
summary: "- **Increments.** Five increments, with a walking skeleton first: 1. the list contract and checks; 2. the steward review route; 3. resolution in the impact engine; 4. template freedom and neutrality; 5."
kind: product
status: accepted
sequence: 2026-12-10T12:01:06.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/402; merge commit 548b8b12e616ae15caa42caa293959c98029d98b"
---

## Context

The architecture (#398) set the components and ADRs 0053–0057. The build will be run by opencode with a local model, so the plan must settle every name, message, order and test in advance, leaving nothing for the executor to decide.

## Decision

- **Increments.** Five increments, with a walking skeleton first:
  1. the list contract and checks;
  2. the steward review route;
  3. resolution in the impact engine;
  4. template freedom and neutrality;
  5. the retired-relationship gap and the consumer contract.

  Every behaviour B1–B27 belongs to exactly one increment. B17 and B23 are P2 but are delivered early, because they share a task with P1 work.
- **Packaging.** It validates only what a reader needs (`validateForPackaging`), so every existing impact corpus file and expected output stays byte-identical.
- **Stored models.** No migration is needed: no list has ever been published, so no stored model holds one. The windowed resolver still falls back to legacy `direction` rows.
- **Starter set.** Its definitions are drafted for steward approval in the build pull request, with `uses` defined against `depends-on`.

## Consequences

- The build stops at each increment boundary with a handoff.
- The merge policy judges list changes with the default branch's validator on fetched data, never the candidate's code.
- Parked items #399 (resolution can match two entries) and #400 (a fixed schema) are not addressed. The plan pins the ADR 0057 resolution order with a test, so #399 can change it deliberately later.

---

AI-Fingerprint: sha256:6aaf12c82edb

🤖 Generated with [Claude Code](https://claude.com/claude-code)
