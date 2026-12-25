---
date: 2026-12-25
slug: test-feature-accept-publishing-full-source-graphs-478
title: "test(feature): accept publishing full source graphs (#478)"
summary: "- Full source graphs are accepted. James Mitchell approved the executable checks from their plain descriptions."
kind: product
status: accepted
sequence: 2026-12-25T20:34:53.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/502; merge commit b807efd2d046a19d0ffed19e60e1ee040530c767"
---

## Context

The feature was built and merged in #497. Earlier features ran their deployed acceptance on this public template, which has no sources, so for this one that would have shown almost nothing. No real division copy was available.

## Decision

- Full source graphs are accepted. James Mitchell approved the executable checks from their plain descriptions.
- Deployed acceptance used a temporary private division and three temporary private sources with invented data, not the template.
- That run is kept as a repeatable script. It deletes only repositories it created, and only when told to.
- Automatic merging and App-granted sources are accepted on the evidence of the local checks, because the temporary division had no GitHub Apps.

## Consequences

- A steward can check any upgraded division with one read-only command.
- The first division with both GitHub Apps should run that command after its first sync, because that is the first time automatic merging of graphs happens on GitHub.
- The workspace gap check now covers a retired source whose repository is gone.
