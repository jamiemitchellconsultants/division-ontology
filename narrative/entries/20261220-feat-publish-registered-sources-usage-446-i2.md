---
date: 2026-12-20
slug: feat-publish-registered-sources-usage-446-i2
title: "feat: publish registered sources' usage (#446, I2)"
summary: "Registered sources publish usage only with the JSON value `true` in `publishUsage`. The projector reuses the C4 loader inside the build's existing checkout."
kind: product
status: accepted
sequence: 2026-12-20T19:05:22.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/458; merge commit 017d54d1d1971d748e792ce875c7dc00c2f46960"
---

## Context

I1 publishes an empty, governed `dist/usage.json`. Registered sources are the steward-reviewed path, so they get usage first. The C4 graph loader already verifies source graphs, but it couldn't read graph files over 1 MiB, and the impact engine reads its evidence entries as they are.

## Decision

Registered sources publish usage only with the JSON value `true` in `publishUsage`. The projector reuses the C4 loader inside the build's existing checkout. Graph content failures become `unavailable` or `invalid` with a closed reason code, and loader messages go only to the build log. Git failures fail the build. Line counts are kept by path beside the evidence. The git helper's output buffer is raised to 256 MiB, and Turtle is read outside the parse guard.

## Consequences

Turning on a registered source's usage is a steward-reviewed `sources.json` change, made after the source owner confirms. A graph that fails the Ontology Kit's coverage rule publishes no usage until it is fixed. Each opted-in source's graph is parsed once more per build. C4 views can read larger graph files.
