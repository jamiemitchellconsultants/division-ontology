---
date: 2026-12-03
slug: fix-reject-altered-traversal-cursors-whose-frontier-is-not-a-walk
title: "fix: reject altered traversal cursors whose frontier is not a walk"
summary: "- Validate restored frontiers against the same walk rules as the forward traversal, and reject violations as `invalidCursor`. - Keep cursors unsigned, as ADR 0020 decided."
kind: product
status: accepted
sequence: 2026-12-03T06:17:07.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/322; merge commit b6c8b4c7f277b5274531c98f40f269e020ccad6c"
---

## Context

ADR 0020 accepts a resolvable cursor alteration as "a client-chosen continuation inside what the caller's read role could already request directly". #162 showed that resolving each reference doesn't guarantee that: an alteration could produce paths no direct request could.

## Decision

- Validate restored frontiers against the same walk rules as the forward traversal, and reject violations as `invalidCursor`.
- Keep cursors unsigned, as ADR 0020 decided. The rule narrows what an alteration can do instead of preventing alteration.

## Consequences

- Cursors the service issues are unaffected.
- Hand-altered cursors can only resume walks that a direct request could have produced.
- Restoration still does one lookup per step. Bounding that work remains #143.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:d7819cb4d5ae
