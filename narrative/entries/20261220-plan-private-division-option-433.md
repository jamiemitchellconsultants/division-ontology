---
date: 2026-12-20
slug: plan-private-division-option-433
title: "Plan: private division option (#433)"
summary: "- One increment of four tasks, because the change is small and has no deployable boundary inside it. - Task 1: the setup guide's visibility choice and caveats (B1, B3). - Task 2: GOVERNANCE.md and README.md publication wording (B8, Q1)."
kind: product
status: accepted
sequence: 2026-12-20T06:38:47.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/436; merge commit d0b77a6b2ab72f42cb33a6988ac7f65b1ee21bb3"
---

## Context

The design (#434) settled four behaviours, B1, B3, B6 and B8, plus Q1, all served by documentation and contract tests. The build needs an ordered, test-first plan that a smaller agent could run without asking anything, and that changes nothing the design decided.

## Decision

- One increment of four tasks, because the change is small and has no deployable boundary inside it.
  - Task 1: the setup guide's visibility choice and caveats (B1, B3).
  - Task 2: GOVERNANCE.md and README.md publication wording (B8, Q1).
  - Task 3: AGENTS.md onboarding consent (B6, B8, Q1).
  - Task 4: full verification.
- The plan gives the exact replacement wording and complete test code, matching short phrases in the existing style of `test/onboarding-docs.test.mjs`.
- `docs/relationships.md` and the PR template keep their "is public" warnings, because overstating the readership is allowed under Q1.

## Consequences

- The build is mechanical: four commits on `feature/private-division-option/build`, all under `npm test` with no credentials.
- The exact wording is fixed in the plan. Rewording later means changing the plan, or editing the tests' short phrases along with the text.
- Nothing tests a public division (U12).
