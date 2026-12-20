---
date: 2026-12-20
slug: docs-feature-amend-usage-architecture-for-trusted-users-444
title: "docs(feature): amend usage architecture for trusted users (#444)"
summary: "Relax through options, defaults and build log warnings rather than new refusals, while keeping the projection format closed and unchanged."
kind: product
status: accepted
sequence: 2026-12-20T19:44:56.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/462; merge commit 6c8f85c92bef7e5464d4003c7a3bce6597005bb6"
---

## Context

The usage projection's first design followed the stricter behaviours: a graph with any evidence outside covered areas was refused, a granted consent file with an extra key was invalid, consent covered every division, and the usage kinds were fixed. Jamie set the principle that the people running divisions and sources are skilled, technical and trusted, so tools should block only where data integrity, consent or security needs it. The behaviours were amended to match (#459), and the architecture had to follow.

## Decision

Relax through options, defaults and build log warnings rather than new refusals, while keeping the projection format closed and unchanged. Evidence outside covered areas is filtered through a loader option only the projector uses, so C4 views and impact analysis keep their behaviour. Consent problems are reported in the build log and as `consent-invalid`; a granted file may carry unused keys and an optional `divisions` list; stewards may set `usageKinds` in `division.json`; git output gets a 1 GiB buffer with an environment override. Kept as blocks: only an explicit yes gives consent, owner confirmation before a registered source's consent is set, the 16 KiB regular consent file, blob and line verification, the stale commit match, a git failure failing the build, the separate consent file, and the closed format.

## Consequences

The projection can now carry usage from graphs the Ontology Kit's own checker refuses, with the dropped evidence counted. The projection does not say which usage kinds produced it; a reader reads `division.json` at the same division commit. A granted owner who names divisions must update the list when the repository is granted to another division. Typos in optional keys no longer void consent but can silently do nothing, so the build log is where owners and stewards see them.
