---
date: 2026-12-03
slug: ci-fall-back-to-github-token-when-the-narrative-refresh-cannot-mint-its
title: "ci: fall back to GITHUB_TOKEN when the narrative refresh cannot mint its App token"
summary: "The narrative refresh treats a failed App-token mint the same way it treats an unconfigured App: it warns and pushes with `GITHUB_TOKEN`. Keeping proposals up to date matters more than having their checks start on their own."
kind: product
status: accepted
sequence: 2026-12-03T12:54:31.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/330; merge commit 0ff2cce68807694229b6f1ed3aaf9eca95ce4a04"
---

## Context

#328 moved the narrative refresh to push with the division-writer App token, so a refreshed proposal would start its required checks. The App's variable and secret are still configured, but the App itself is gone. The refresh failed outright instead of falling back.

## Decision

The narrative refresh treats a failed App-token mint the same way it treats an unconfigured App: it warns and pushes with `GITHUB_TOKEN`. Keeping proposals up to date matters more than having their checks start on their own.

## Consequences

Proposals keep being refreshed whatever state the App is in. While the App is missing, a refreshed proposal's checks again have to be started by hand, and each run shows a warning saying why. Restoring the App, or removing the stale `DIVISION_SYNC_APP_*` settings, is a separate decision.
