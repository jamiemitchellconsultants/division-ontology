---
date: 2026-12-05
slug: fix-name-the-saver-in-the-view-picker-not-the-sign-in-subject-358
title: "fix: name the saver in the view picker, not the sign-in subject (#358)"
summary: "Record the display name from the saver's token with each arrangement save, in the journal payload and a nullable projection column, and show it in the picker with the subject as fallback."
kind: product
status: accepted
sequence: 2026-12-05T07:34:58.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/371; merge commit fe5613cc3a547d41d7465f3bfa3b5d5c27891634"
---

## Context

At the #305 user-phase acceptance on 4 December 2026, the view picker named each view's saver by sign-in subject rather than a person, falling short of B28. It was accepted as a known limitation and parked as #358. Arrangement records kept only the actor's issuer and subject, so a readable name had to be stored or resolved.

## Decision

Record the display name from the saver's token with each arrangement save, in the journal payload and a nullable projection column, and show it in the picker with the subject as fallback. Rejected: making the name part of the shared `Actor` and journal columns for every workspace write (wider than this issue, and it changes the shared journal shape), and resolving names from Keycloak or Entra at read time (needs provider admin credentials and a cache).

## Consequences

The picker names people for every save made from now on; older saves show the subject until re-saved. Names are a snapshot at save time, so a later rename at the identity provider is not reflected until the next save. The assessment page and contributions still identify people by subject, deliberately left open. Demo realms depend on Keycloak's default profile scope, now guarded by the L16 regression check.

---

AI-Fingerprint: sha256:560175bb87d0

🤖 Generated with [Claude Code](https://claude.com/claude-code)
