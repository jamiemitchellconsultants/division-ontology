---
status: accepted
date: 2026-11-29
feature: 244
---

# 0043 — Read oversized contribution revisions in parts

Feature: docs/features/bound-workspace-api-working-sets/

## Context

B12 requires an authorised reader to recover a complete stored contribution and its provenance in the workspace. A valid annotation or codifying relationship may exceed the buffered API budget by itself. An interruption or workspace change must preserve revision consistency.

## Decision

Keep the authoritative contribution and journal representation. Derive a complete UTF-8 wire record and a length and SHA-256 digest for its active revision. Store records larger than 256 KiB as indexed 256 KiB parts in PostgreSQL. Maintain this projection with contribution writes and replay and backfill existing records. Read smaller records in one part.

Use a protected API operation that returns one base64-encoded part and the next token, bound to the active generation, snapshot, journal head, owner, contribution ID and revision. Validate the request and reader policy on every call. The Web client retains the read position in the open record view, verifies length and digest, and reconstructs the complete contribution.

## Consequences

Bounded reads stay within the existing API and database access boundary. Existing records can be opened after backfill. Replay can rebuild the parts, and an edit or activation invalidates the read cursor. Splitting UTF-8 at byte boundaries requires the client to decode across parts and treat them as one record.

## Alternatives considered

- **Stream a separate download.** The chosen workflow opens records in the workspace and resumes from an application cursor.
- **Slice the full JSON value from storage for each part.** Serving later parts can repeatedly materialize the same large value in the database.
- **Set a new maximum on contribution writes.** Existing stored records would still need a complete read path.
