---
date: 2026-12-20
slug: docs-feature-plan-usage-projection-445
title: "docs(feature): plan usage projection (#445)"
summary: "The plan builds the feature in three increments. First a walking skeleton that publishes and governs an empty projection. Then registered sources with `publishUsage: true`. Then granted consent, withdrawal and stale carry."
kind: product
status: accepted
sequence: 2026-12-20T18:17:10.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/454; merge commit 562fdfccf762c1ad8d5b85120a08c2ddea151299"
---

## Context

Feature #441's vision, behaviours and architecture (#448, #450, #452) are merged. The build needs a plan that a developer or a smaller model can follow without re-deciding anything, cut into increments that each leave the division building, checked and syncing. Prototyping the plan turned up two things the architecture didn't foresee: the impact engine reads loader evidence entries as they are, and the C4 git helper cannot read a graph file larger than 1 MiB.

## Decision

The plan builds the feature in three increments. First a walking skeleton that publishes and governs an empty projection. Then registered sources with `publishUsage: true`. Then granted consent, withdrawal and stale carry. Every task has a complete test file and its code. The evidence line count is kept in a per-path `lineCounts` map on the loaded graph, not on each evidence entry, so the impact engine's input is unchanged. The C4 git helper gets a 256 MiB output buffer, and the loader reads each Turtle file outside its parse guard, so git failures stay infrastructure failures. Rejected alternatives were stripping the field in the impact input, which would put feature code in the impact path, and splitting the reference graph across files, which would hide the buffer defect.

## Consequences

The build phase follows `docs/detailed-implementations/usage-projection/`, one increment per session, stopping at each boundary. ADR 0062 rule 5 differs in one detail from the plan, where the count is kept, and that is flagged for review. C4 views can now read source graphs whose files are larger than 1 MiB. A git failure while reading a graph file is reported as a git error, where before it was reported as invalid Turtle.
