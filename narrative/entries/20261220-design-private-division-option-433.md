---
date: 2026-12-20
slug: design-private-division-option-433
title: "Design: private division option (#433)"
summary: "- The founder makes the division's visibility a required choice at creation, public or private, with no recommendation. Public isn't prevented, but behaviours and tests cover the private division only."
kind: product
status: accepted
sequence: 2026-12-20T06:26:02.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/434; merge commit 604f00df8c51afb7c7ae8805c8c92f5979030694"
---

## Context

A founder creating a division from this template could only create a public one. The setup guide required confirming a public repository and ran `gh repo create --public`. GOVERNANCE.md, README.md and AGENTS.md said "This repository is public" in every copy. A division covers a business area, so it's expected to be private, and a private source's owner could join only by making their whole ontology public. The template itself never holds sources. Two GitHub constraints shaped the design: branch protection and required checks on a private repository need a paid plan, and a Pages site from a private repository is public unless the account can publish Pages privately.

## Decision

- The founder makes the division's visibility a required choice at creation, public or private, with no recommendation. Public isn't prevented, but behaviours and tests cover the private division only.
- Before creation, the setup guide states the paid-plan and Pages caveats briefly. The Pages workflow is kept unchanged. The users are technically competent GitHub admins, so there's no read-back, no recorded warnings and no scripted failure handling (B2, B4, B5, B7 and Q2 retired on review).
- [ADR 0058](docs/adr/0058-word-publication-statements-for-any-division-visibility.md): word the publication statements so they're true for any visibility, rather than adding a `--visibility` flag to `init-division`.
- [ADR 0059](docs/adr/0059-read-division-visibility-live-when-onboarding-a-source.md): when onboarding a private source, the agent reads the division's visibility live from GitHub and asks for consent matching it. It stores the visibility nowhere.
- The vision's outcome 1 was amended in place by the feature owner so it sets no visibility preference. The analyst's pushback about the Pages premise was dismissed by the owner.

## Consequences

- The changes stay in documents an agent reads, and `init-division`, the sync, the merge policy and the Apps are unchanged.
- A private division on GitHub Free doesn't enforce its merge policy. The setup only warns about this and doesn't check the plan.
- Deliberately open: changing an existing division's visibility; GitHub `internal` visibility; who can propose relationships by fork in a private division; metadata-only sources (#425, deferred).
