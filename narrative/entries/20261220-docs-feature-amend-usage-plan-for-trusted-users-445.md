---
date: 2026-12-20
slug: docs-feature-amend-usage-plan-for-trusted-users-445
title: "docs(feature): amend usage plan for trusted users (#445)"
summary: "Fold the consent relaxations (B25, B26) into increment 3's Task 10, which writes those readers anyway, and put the remaining relaxations in a new increment 4 after the granted path exists, so the tolerant loader and the usage kinds reach…"
kind: product
status: accepted
sequence: 2026-12-20T20:34:41.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/468; merge commit 6f9ceba508306aee0057c7ef1af8587cd28c4a4a"
---

## Context

The architecture was amended for trusted users (ADR 0064), so the approved plan would have built consent readers that refuse extra keys, a fixed set of usage kinds, a loader that refuses uncovered evidence and a 256 MiB git ceiling. Increments 1 and 2 were already merged; increment 3 had not started.

## Decision

Fold the consent relaxations (B25, B26) into increment 3's Task 10, which writes those readers anyway, and put the remaining relaxations in a new increment 4 after the granted path exists, so the tolerant loader and the usage kinds reach every source origin at once. Keep one commit per task and the same detailed-plan form as increments 1 to 3.

## Consequences

The build gains one increment (four tasks) and one build pull request. Three existing I2 tests change: the registered-consent unit test (non-boolean values become `consent-invalid`) and the tests that used uncovered evidence as their example of an invalid graph, which now use a graph file that is not Turtle. B7 and B16 stay listed under I2, where they were first delivered, and are changed to their amended meaning in Task 14.
