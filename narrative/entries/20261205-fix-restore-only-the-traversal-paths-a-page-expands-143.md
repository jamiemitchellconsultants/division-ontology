---
date: 2026-12-05
slug: fix-restore-only-the-traversal-paths-a-page-expands-143
title: "fix: restore only the traversal paths a page expands (#143)"
summary: "Restore a path only when the page dequeues it for expansion. Share lookups by reference within a request. Count each restoration lookup against the examined budget, and stop the page before a restoration whose worst case would go over it."
kind: product
status: accepted
sequence: 2026-12-05T08:10:16.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/382; merge commit 107651031d9520caa9955bc2e0170442d85b8682"
---

## Context

Issue #143, deferred from the developer-plan review of PR #134: every continued page rebuilt each queued path from the cursor before walking. Each step cost a published-record or contribution lookup, and each runtime step two more endpoint lookups. None of it counted against ADR 0019's 1,000-row budget, which only the cursor size cap limited. On the new depth-3 fixture a page did up to 117 restoration lookups outside the budget, so wide or deep walks could make later pages slow or time out.

## Decision

Restore a path only when the page dequeues it for expansion. Share lookups by reference within a request. Count each restoration lookup against the examined budget, and stop the page before a restoration whose worst case would go over it. Rejected: a batch existence check of every queued reference at page start. It would keep altered-cursor errors on the first page, but the rows it reads still grow with the frontier, which is the cost #143 removes.

## Consequences

Restoration work grows with the nodes a page expands, not with the size of the frontier, and per-request work stays bounded by one budget. Issued cursors and the resume position are unchanged. A hand-altered cursor whose bad path sits behind valid ones now fails with 422 `invalidCursor` on the page that reaches it, not on the first page. The pages before it come from the valid paths ahead of it. This loosens the letter of B9 for altered cursors only. It is recorded in ADR 0019, and the behaviour text is not amended here.

---

AI-Fingerprint: sha256:c81e12bde340

🤖 Generated with [Claude Code](https://claude.com/claude-code)
