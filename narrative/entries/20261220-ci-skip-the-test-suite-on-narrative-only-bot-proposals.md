---
date: 2026-12-20
slug: ci-skip-the-test-suite-on-narrative-only-bot-proposals
title: "ci: skip the test suite on narrative-only bot proposals"
summary: "CI skips its suite on narrative proposals. A proposal qualifies only when it is on an `automation/narrative-pr-*` branch, was opened by `github-actions[bot]` and changes only `Narrative.md` and `narrative/`."
kind: product
status: accepted
sequence: 2026-12-20T19:40:28.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/463; merge commit 78b2eaec820870d687cd0cd066d63bc49b148cf6"
---

## Context

Every merged decision PR produces a narrative proposal PR from `github-actions[bot]` that touches only `Narrative.md` and one fragment. Each one, and each refresh after main moves, ran the full CI suite (Node 24 and 20 builder tests, the relationship check and the .NET API-contract build) for no benefit, because none of those jobs reads the narrative files.

## Decision

CI skips its suite on narrative proposals. A proposal qualifies only when it is on an `automation/narrative-pr-*` branch, was opened by `github-actions[bot]` and changes only `Narrative.md` and `narrative/`. The skip is a job-level `if:`, which still satisfies the required checks. Rejected: a workflow-level `paths-ignore`, which leaves required checks pending forever, and skipping on branch and author alone, which someone with write access could get round by pushing code to the proposal branch.

## Consequences

Narrative proposals merge after only `feature-gate`, `merge-policy` and `validate-narrative`. If the narrative tooling ever writes to other paths, those PRs fall back to the full suite automatically. The `scope` job adds a skipped job to every other PR's graph, which costs nothing measurable.
