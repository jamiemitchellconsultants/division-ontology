---
date: 2026-12-03
slug: ci-push-narrative-refreshes-with-the-division-writer-app-token
title: "ci: push narrative refreshes with the division-writer App token"
summary: "Narrative refreshes now push with the division-writer App token, so the push starts the required checks itself. `GITHUB_TOKEN` is kept only as a fallback for repositories where the App isn't configured."
kind: product
status: accepted
sequence: 2026-12-03T12:48:53.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/328; merge commit 8e1a18123b0c2499c8b59fc397ffa4f50cc259da"
---

## Context

Narrative proposal PRs are refreshed automatically whenever `main` moves. The refresh push used `GITHUB_TOKEN`, which by GitHub's design starts no workflows. Each refreshed proposal was left without its required `merge-policy` check until someone noticed and started it by hand.

## Decision

Narrative refreshes now push with the division-writer App token, so the push starts the required checks itself. `GITHUB_TOKEN` is kept only as a fallback for repositories where the App isn't configured.

## Consequences

Refreshed proposals become mergeable without manual intervention. The division-writer App now also writes to `automation/narrative-pr-*` branches, which widens where its credential is used. Newly created proposals are still opened with `GITHUB_TOKEN`, so their checks still have to be started by hand. If a refresh merges workflow-file changes from `main`, the push still needs a `workflows` permission that neither token has, and the action skips that branch with a warning, the same as before.
