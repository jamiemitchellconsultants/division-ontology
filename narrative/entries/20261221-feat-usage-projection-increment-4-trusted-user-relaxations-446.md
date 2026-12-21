---
date: 2026-12-21
slug: feat-usage-projection-increment-4-trusted-user-relaxations-446
title: "feat: usage projection increment 4, trusted-user relaxations (#446)"
summary: "Filter uncovered evidence through a loader option only the projector uses, so the projection publishes what is verified and covered while C4 views keep their stricter rule."
kind: product
status: accepted
sequence: 2026-12-21T03:52:09.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/472; merge commit 9221b1d8dec4ddc59df8336bf02d383e755d1d02"
---

## Context

The behaviours and architecture were amended for trusted users (#459, #462, ADR 0064): the projection should block only for data integrity, consent or security. After I3, three refusals were left: a graph with any evidence outside covered areas was reported invalid and published nothing, the usage kinds were fixed for every division, and git output over 256 MiB failed the build with no way to raise it.

## Decision

Filter uncovered evidence through a loader option only the projector uses, so the projection publishes what is verified and covered while C4 views keep their stricter rule. Let stewards set `usageKinds` in the steward-governed `division.json` rather than in the projection format. Read git output with a 1 GiB buffer and let a division raise it with an environment variable, keeping an overflow as a build failure.

## Consequences

Sources whose graphs the Ontology Kit's checker refuses only for coverage now publish their covered usage, with the dropped evidence counted. A division can widen or narrow what counts as usage; readers find the list in `division.json` at the same commit. A source with very large graph files needs the variable set, and a malformed value fails the build.
