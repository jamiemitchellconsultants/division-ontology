---
status: accepted
date: 2026-12-20
feature: 433
---

# 0058 — Word publication statements for any division visibility

Feature: docs/features/private-division-option/

## Context

GOVERNANCE.md, README.md and AGENTS.md say "This repository is public" as fact, and every division created from the template inherits that wording. A division created as private would then carry false statements about who reads its catalog and its sources' content (private-division-option#B8). A statement must never name a narrower readership than the repository's real visibility (Q1). The analyst left open whether `init-division` should write wording for the chosen visibility or the wording should hold for any visibility (U5).

## Decision

Rewrite the publication statements once so that each is true whatever the division's visibility: the catalog, the sources' concepts and descriptions, and the relationship list and its review are readable by everyone who can read this repository, which is everyone when the repository is public. `init-division` is not changed and takes no visibility argument.

## Consequences

- The template, which is public, stays accurate with the same wording a private division inherits.
- The wording stays true if an administrator later changes a division's visibility, which the feature leaves out of scope.
- A reader has to know the repository's visibility to know the exact readership. Onboarding gets it live from GitHub (ADR 0059).
- Contract tests pin that none of the three files says the repository is public.

## Alternatives considered

- **A `--visibility` flag on `init-division` that writes public or private wording.** Exact wording, but it adds code and tests, and the text goes stale if the visibility changes later. Rejected by the feature owner.
- **Leave the public wording and let a private division edit it.** Leaves false statements in every private division unless each founder remembers to fix them, which breaks B8.
