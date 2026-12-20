---
date: 2026-12-20
slug: chore-require-node-24-and-drop-the-node-20-ci-job
title: "chore: require Node 24 and drop the Node 20 CI job"
summary: "Make Node 24 the minimum supported runtime. Raise `engines` to `>=24`, update the documented requirement, and remove the Node 20 CI job instead of continuing to test a runtime the package no longer supports."
kind: product
status: accepted
sequence: 2026-12-20T19:54:19.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/466; merge commit 0d39a9161649a6ff3a547e711154f301c065efd0"
---

## Context

#427 moved every workflow to Node 24 and kept a temporary Node 20 job, so that each pull request proved the builder still ran on Node 20 while `engines` stayed at `>=20`. #440 then moved the GitHub Actions themselves onto the Node 24 runtime. Node 20 reached end of life in April 2026. Since #427, CI has run the full suite on Node 24 on every pull request.

## Decision

Make Node 24 the minimum supported runtime. Raise `engines` to `>=24`, update the documented requirement, and remove the Node 20 CI job instead of continuing to test a runtime the package no longer supports.

## Consequences

Running on Node 20 or 22 is no longer supported or tested. Because `engine-strict` is not set, `npm` warns about the engine mismatch and does not refuse to install. Each push saves one CI job. Division copies made from this template inherit the Node 24 floor the next time they take template changes.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
