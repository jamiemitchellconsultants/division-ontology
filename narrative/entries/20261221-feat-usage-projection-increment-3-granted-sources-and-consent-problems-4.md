---
date: 2026-12-21
slug: feat-usage-projection-increment-3-granted-sources-and-consent-problems-4
title: "feat: usage projection increment 3, granted sources and consent problems (#446)"
summary: "Read a granted source's consent from `.division-usage.json` at the imported commit, inside the import's existing checkout, and never let it change the catalog import."
kind: product
status: accepted
sequence: 2026-12-21T03:36:56.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/470; merge commit d4473289e2f48668223c4eac7c3e7328efdb1614"
---

## Context

I2 published usage for registered sources only. Granted sources join a division without a steward, so their owners need their own way to consent, and the amended behaviours (#459, ADR 0064) ask that consent problems are reported rather than silent and that an owner can name the divisions consent covers. A granted source whose access is removed is carried stale in the catalog and must not lose or misstate its usage.

## Decision

Read a granted source's consent from `.division-usage.json` at the imported commit, inside the import's existing checkout, and never let it change the catalog import. Give a clear answer for `schemaVersion` 1 and a boolean `publishUsage`, honour an optional `divisions` list by exact namespace match, report unused keys and every unclear file in the build log, and list unclear consent as `consent-invalid`. Carry a stale source's previous entry only when its commit matches.

## Consequences

Granted owners can opt in, opt out and limit consent without asking stewards. A registered source with a mistyped `publishUsage` now shows as invalid consent instead of quietly not published. Usage withdrawn by an owner disappears from the next projection but stays in git history. A stale source whose previous entry is missing is listed as not readable.
