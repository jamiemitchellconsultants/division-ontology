---
date: 2026-12-20
slug: docs-feature-amend-usage-behaviours-for-trusted-users-443
title: "docs(feature): amend usage behaviours for trusted users (#443)"
summary: "Hard blocks stay only for integrity, consent and security."
kind: product
status: accepted
sequence: 2026-12-20T19:00:56.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/459; merge commit 489f0f7cfee58786987e76dfa240be871616f60b"
---

## Context

The first build increments exposed a list of restrictions this feature puts on users: a whole graph refused for uncovered evidence, silent consent failures, no per-division consent, and fixed usage kinds. Jamie reviewed them and set the principle that the tools should enable skilled, trusted users and block only where genuinely needed.

## Decision

Hard blocks stay only for integrity, consent and security. Everything else becomes a default, an option or a warning: uncovered evidence is filtered and counted (B7), consent problems are reported (B25), granted consent may name divisions (B26), and stewards may choose the usage kinds (B27).

## Consequences

The architecture and plan are amended next. The graph loader gains a mode that keeps uncovered evidence, the consent file allows extra fields and an optional division list, and `division.json` gains an optional usage-kinds setting. The projection format does not change. A graph the Ontology Kit's checker would refuse can still publish its covered evidence here.
