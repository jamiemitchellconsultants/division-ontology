---
date: 2026-12-20
slug: feat-publish-a-usage-projection-446
title: "feat: publish a usage projection (#446)"
summary: "Build the usage projection as planned: a pure format module that validates every projection before writing it; a projector that reuses the C4 graph loader inside each source's existing checkout; consent from `publishUsage: true` in…"
kind: product
status: accepted
sequence: 2026-12-20T18:31:17.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/456; merge commit e2180dd843a92a6bb034f8184eaa34ec6f0aa536"
---

## Context

Feature #441's plan (#454) is merged. Confluence-ontology-import#112 needs `dist/usage.json` in the published division to convert usage into catalog evidence, and the format in ADR 0060 is the contract between them.

## Decision

Build the usage projection as planned: a pure format module that validates every projection before writing it; a projector that reuses the C4 graph loader inside each source's existing checkout; consent from `publishUsage: true` in `sources.json` or a granted source's `.division-usage.json`; stale granted sources carried from the committed projection. `dist/usage.json` is a generated file for check, sync, merge policy and the refresh body.

## Consequences

Every division build after merge writes `dist/usage.json`, and `npm run check` fails when it is stale. The first scheduled sync after merge proposes it as a generated-only pull request, eligible for automatic merge. Usage stays off until a source opts in.
