---
date: 2026-12-25
slug: docs-feature-vision-for-publishing-full-source-graphs-478
title: "docs(feature): vision for publishing full source graphs (#478)"
summary: "The built repository will collect the full graph of each source whose owner agrees, including inferred claims, coverage and the text the claims cite, and will be enough on its own to query and to deploy the workspace from."
kind: product
status: accepted
sequence: 2026-12-25T13:28:25.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/485; merge commit 965e2f577f1fc5e0f4422fdc212c21acb1ebacb2"
---

## Context

A division made from this template collects its sources into its own repository. Skilled users work in that repository, and people without access to it use the deployed workspace. The repository collects only vocabulary and, with consent, a usage summary. The full graphs and the text they cite stay in the sources, so building a workspace snapshot needs a checkout of every source, one missing checkout stops the build, and a source's knowledge cannot reach a new release once the source has gone. Issue #197 asked for full graphs in the catalog. It was set aside for #198, and the usage projection (#441) met only part of the need.

## Decision

The built repository will collect the full graph of each source whose owner agrees, including inferred claims, coverage and the text the claims cite, and will be enough on its own to query and to deploy the workspace from. A steward can retire a source and keep its last ontology and graph; removing a source still removes it, and an owner's withdrawal removes the graph and text from the current release. One agreement per source, off by default, covers both graph and text. Access to the built repository is the only control on reading it. Rejected: collecting claims and locations without text, which would leave the workspace dependent on sources and lost claims impossible to check; a second interactive viewer, because the workspace already has one; and keeping every vanished source automatically, because an outage could look like a retirement.

## Consequences

Source text enters the built repository and stays in its Git history after an owner withdraws, so the existing usage consent cannot stand in for this agreement. ADR 0030, which keeps page text inside the signed-in workspace, will need revisiting. The built repository grows with every collected version, within GitHub's file and repository limits, and no large or Confluence graph has been measured yet. Left open for later phases: merge approval for graph changes, evidence outside covered areas, stale granted sources, size budgets and file layout, and whether the C4 command line also stops needing checkouts (#477).
