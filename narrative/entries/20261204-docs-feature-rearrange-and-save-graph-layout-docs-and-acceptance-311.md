---
date: 2026-12-04
slug: docs-feature-rearrange-and-save-graph-layout-docs-and-acceptance-311
title: "docs(feature): rearrange and save graph layout docs and acceptance (#311)"
summary: "Jamie accepted both as a known limitation for this release, so they do not block the User phase, and tracked them in #359 to pick up if they become significant."
kind: product
status: accepted
sequence: 2026-12-04T18:06:15.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/360; merge commit 343e6cb67a55d2724ff71cd3b22e18a50684cbc2"
---

## Context

Acceptance on the reference large fixture found two intermittent misses:

- Q3: a held entity that left the graph on a direction change came back away from its held position in two of four runs.
- Q8: the view centre moved after Restore or a maximised resize in two of three Mac runs. It passed on the home lab.

It is not established whether the cause is the build or the measurement checks.

## Decision

Jamie accepted both as a known limitation for this release, so they do not block the User phase, and tracked them in #359 to pick up if they become significant. The view picker showing the saver's subject ID, not a name, was also accepted and parked in #358. A pushback to the build was raised and then withdrawn.

## Consequences

The feature can close with Q3 and Q8 open as a tracked limitation. Readers may occasionally see a held entity, or the view centre, shift on very large graphs. The next step on #359 is to record coordinates and timings in the two checks, which would tell a build defect from a measurement artefact. The VoiceOver listening pass stays optional.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:d7bdb0f9026a
