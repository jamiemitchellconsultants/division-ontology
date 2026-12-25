---
date: 2026-12-25
slug: docs-feature-behaviours-for-publishing-full-source-graphs-478
title: "docs(feature): behaviours for publishing full source graphs (#478)"
summary: "A graph arrives with its source's ontology, at the same commit and with no extra setting, and changes merge automatically. Only the lines that claims cite are collected, with the title and address of exported pages."
kind: product
status: accepted
sequence: 2026-12-25T15:12:52.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/489; merge commit 05f1e0b243e9623376bf03cbed9ef8e9fe0f219a"
---

## Context

The amended vision asks for each source's full graph to be imported the way its ontology is, and for the division repository to be enough to query and to deploy the workspace from. Three existing rules stood in the way. One citation outside a source's covered areas stops a whole workspace snapshot. A registered source that has gone breaks the build until it is removed. The snapshot build needs a checkout of every source. The demo sources also have no denotations or reviewed links, so they could not prove questions that join sources.

## Decision

A graph arrives with its source's ontology, at the same commit and with no extra setting, and changes merge automatically. Only the lines that claims cite are collected, with the title and address of exported pages. Evidence outside covered areas is kept and marked. A missing or broken graph is shown with its status and reason and never blocks an ontology, and no older graph stands in for a broken one. The workspace snapshot builds from the division repository alone. A steward can retire a source, which keeps its last imported data until a steward un-retires it. Six fixed questions, on a linked version of the demo sources, prove the result before and after a source is retired. Rejected: collecting whole cited files, as more than is needed; refusing or filtering graphs with uncovered evidence; keeping the last valid graph when a new one is broken; and showing graph counts and coverage in the catalog.

## Consequences

After import, the division repository can no longer recompute a cited file's fingerprint, because it holds only the cited lines. The import checks it, and it still identifies the file. The workspace snapshot carries whole files today, so that part of its format has to change. A careless commit can remove a source's graph from the current release until it is fixed. The C4 command line still needs source checkouts, so it cannot run on a division with a source that has gone (#477). Where graphs, cited text and retirement are recorded is left to the architect.
