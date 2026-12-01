---
date: 2026-12-01
slug: feat-fixture-add-a-demo-profile-with-realistic-system-content
title: "feat(fixture): add a demo profile with realistic system content"
summary: "Add the richer content as an opt-in `demo` profile layered on the standard fixture, and point only the demo commands at it."
kind: product
status: accepted
sequence: 2026-12-01T07:30:21.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/273; merge commit b69745602a7ea88dfa36be4901098a997cba3132"
---

## Context

The synthetic Ecommerce, Warehouse and Accounting repositories had one container, one component and one outbound link each. That made C4 and Workspace demos look thin to non-technical audiences. The same fixture also feeds the C4 acceptance runs, the recorded impact corpus, the workspace browser and graph-regression checks, and the home-lab acceptance. Those pin its exact nodes, paths and digests.

## Decision

Add the richer content as an opt-in `demo` profile layered on the standard fixture, and point only the demo commands at it. The rejected alternative was enriching the standard fixture itself: that would have meant regenerating recorded expectations and changing what every acceptance suite asserts, all for presentation. The demo profile uses graph schema 2 so that decision and behaviour records can appear. It routes component-level flows to components in other containers, so container views show only containers, people and external systems.

## Consequences

Demos now show realistic structure at every C4 level, along with design records, inferred links, unbound integrations and coverage gaps. The standard fixture and everything that pins it are untouched. The demo profile is covered by its own test, but no recorded corpus or browser check pins it, so its content can change without regenerating expectations. Everything in it is invented and is documented as not being evidence about real systems.

---

AI-Fingerprint: sha256:d1bc31b4167e

🤖 Generated with [Claude Code](https://claude.com/claude-code)
