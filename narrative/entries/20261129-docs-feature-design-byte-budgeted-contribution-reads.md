---
date: 2026-11-29
slug: docs-feature-design-byte-budgeted-contribution-reads
title: "docs(feature): design byte-budgeted contribution reads"
summary: "- Share one serialized response budget across graph attachments and issue a start cursor for a collection with a zero-entry prefix."
kind: product
status: accepted
sequence: 2026-11-29T08:22:19.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/260; merge commit a91d763ec86a54f7c726cd5aa623d757f8fb4a62"
---

## Context

The [merged analyst amendment](https://github.com/jamiemitchellconsultants/division-ontology/pull/258) introduced a 5 MiB buffered response envelope, independent continuation when traversal attachment space runs out, and in-workspace reads of oversized contribution revisions. The initial architecture sized collections by entry count and had no resumable record read.

## Decision

- Share one serialized response budget across graph attachments and issue a start cursor for a collection with a zero-entry prefix. [ADR 0042, superseding ADR 0039](https://github.com/jamiemitchellconsultants/division-ontology/blob/5bbaa281b40c0b1233342920032ab5151aece6e8/docs/adr/0042-budget-contribution-pages-by-serialized-response-bytes.md)
- Derive revision-pinned 256 KiB record parts in PostgreSQL and serve them through workspace-authorised continuations. [ADR 0043](https://github.com/jamiemitchellconsultants/division-ontology/blob/5bbaa281b40c0b1233342920032ab5151aece6e8/docs/adr/0043-read-oversized-contribution-revisions-in-parts.md)
- Qualify the actual serialized Lambda envelope alongside deployed API peak memory and the separate PostgreSQL budget. [ADR 0044, superseding ADR 0041](https://github.com/jamiemitchellconsultants/division-ontology/blob/5bbaa281b40c0b1233342920032ab5151aece6e8/docs/adr/0044-measure-serialized-envelopes-with-deployed-working-sets.md)

## Consequences

Backfill the contribution metadata and record parts before the API and Web cutover. Clients can continue each collection independently and resume an oversized record from the next unread part of the same revision. The release fixtures measure the whole response envelope and verify parity without logging contribution bodies.

AI-Fingerprint: sha256:56cb0b7d8192
