---
date: 2026-12-25
slug: docs-feature-amend-vision-to-import-graphs-like-ontologies-478
title: "docs(feature): amend vision to import graphs like ontologies (#478)"
summary: "This corrects `docs-feature-vision-for-publishing-full-source-graphs-478`."
kind: product
status: accepted
sequence: 2026-12-25T15:03:54.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/487; merge commit d4932ed6fac12dd31f8a8b7dadaa83e331a21078"
---

## Context

The accepted vision (`docs-feature-vision-for-publishing-full-source-graphs-478`, PR #485) asked for a separate owner agreement before a graph is collected, a withdrawal process, and attention to hosting size limits. The first draft of the behaviours showed the cost: about 12 of its 29 behaviours added governance or limits that ontology import does not have. The product owner then said that the team responsible for a built division repository will probably also own the contributing repositories, that source data is patchy, and that data sovereignty and lifecycle should not be emphasised.

## Decision

This corrects `docs-feature-vision-for-publishing-full-source-graphs-478`. A source's graph is imported the way its ontology is imported today: registering or granting the source is enough, and the graph and the lines it cites follow when the source has one. Whole files are not collected. There is no separate graph agreement or withdrawal. Retirement is kept, but small: a steward marks a source as retired, and its last imported data stays. Size limits are out of scope until there is enough data to justify changing how it is stored. The rest of the vision stands: the full graph, answers from a clone, and a workspace built from the division repository alone.

## Consequences

The feature becomes mostly an extension of the existing import, with fewer behaviours to build. Existing divisions will start collecting graphs and cited lines at their first sync after upgrading, without a further setting. UsageConsent still governs `dist/usage.json`, although the same claims will also be in the collected graph. If a division ever takes in sources from owners who need more control, that will need a new decision.
