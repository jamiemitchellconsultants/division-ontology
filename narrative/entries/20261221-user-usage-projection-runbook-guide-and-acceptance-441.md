---
date: 2026-12-21
slug: user-usage-projection-runbook-guide-and-acceptance-441
title: "User: usage projection runbook, guide and acceptance (#441)"
summary: "Acceptance follows the relationship master list precedent: every walkthrough step with an expected result is automated, in one local check per behaviour and quality attribute and a read-only deployed script."
kind: product
status: accepted
sequence: 2026-12-21T04:32:07.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/475; merge commit 62090234007ccf191ffff0efbcc1d7469b2cb96d"
---

## Context

Feature #441 publishes a usage projection, `dist/usage.json`, so that a converter can see which source repositories evidence a technology or pattern. Its build merged in four increments. The user phase has to show, from the outside, that every behaviour and quality attribute holds in a local build and in the deployed division, and give stewards, source owners and readers a runbook and a guide.

## Decision

Acceptance follows the relationship master list precedent: every walkthrough step with an expected result is automated, in one local check per behaviour and quality attribute and a read-only deployed script. The deployed environment is the public division repository's `main`. Because the scheduled sync is disabled there, the first projection is published by a hand-made generated-only pull request (#474), and the runbook documents that path next to the sync.

## Consequences

Anyone can rerun acceptance with `npm run acceptance:usage` and `node test/acceptance/usage-projection-deployed.mjs read`. Most behaviours can only be accepted locally until a real source consents on the deployed division, because `main` has no sources; the results table says so behaviour by behaviour. The Q1 timing was measured in a cloud container, not on a GitHub-hosted runner.
