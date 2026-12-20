---
status: accepted
date: 2026-12-20
feature: 433
---

# 0059 — Read the division's visibility live when onboarding a source

Feature: docs/features/private-division-option/

## Context

When an agent adds or joins a private source, the consent it asks the source owner for depends on who reads the division: everyone with read access in a private division (private-division-option#B6). If the visibility can't be read, it must stop rather than assume (B7). The user decided that the visibility is read live from GitHub, not stored (U2). The steward approving a registration needs to see which readership the owner accepted (B6).

## Decision

The AGENTS.md onboarding rule tells the agent to run `gh repo view <division owner/name> --json visibility` before asking for consent. It asks for consent matching the returned visibility, and stops and reports if the command fails. The agent states the visibility it read in the registration pull request's body, or, for a granted source, in its report to the source owner. Nothing is written to `division.json` or `sources.json`.

## Consequences

- Consent always matches the visibility at the moment of onboarding, including after an administrator changes it.
- `division.json` and the `sources.json` schema stay as they are, so the builder, the checks and the merge policy are untouched.
- The visibility a steward sees in a registration pull request is a record of what the agent read at the time, not a live value.
- Onboarding needs `gh` access that can read the division repository, which an agent onboarding a source already has.

## Alternatives considered

- **Record the visibility in `division.json` at setup.** It can drift from GitHub's real setting. Rejected by the user (U2).
- **Add a visibility field to each `sources.json` entry.** A schema change to the builder and the merge policy, and the same drift problem.
- **Record and also check live, stopping on a mismatch.** Adds a stored value whose only use is to disagree with the live one.
