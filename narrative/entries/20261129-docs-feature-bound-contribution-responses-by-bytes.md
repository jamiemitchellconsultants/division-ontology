---
date: 2026-11-29
slug: docs-feature-bound-contribution-responses-by-bytes
title: "docs(feature): bound contribution responses by bytes"
summary: "Keep 50 as the maximum entry count and qualify against a 5 MiB buffered response envelope. Graph attachments share the available bytes and provide independent continuations, including when a first page has space for zero entries."
kind: product
status: accepted
sequence: 2026-11-29T08:03:59.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/258; merge commit f82782147a60bfd3496bbc4a710b6f460fff1762"
---

## Context

Developer planning showed that fixed 50-entry pages can exceed the buffered Lambda limit for valid stored annotations. A traversal can also exceed the limit by combining individually valid pages from different contribution owners. [Analyst pushback](https://github.com/jamiemitchellconsultants/division-ontology/issues/246#issuecomment-7252443722)

## Decision

Keep 50 as the maximum entry count and qualify against a 5 MiB buffered response envelope. Graph attachments share the available bytes and provide independent continuations, including when a first page has space for zero entries. An authorised reader can open an oversized contribution in the workspace and resume reading the same revision in bounded responses.

## Consequences

The architect must update the paging and qualification decisions before planning resumes. Acceptance now covers fixed-size fixture parity, large entries, repeated and distinct graph owners, empty prefixes with continuations, and reconstruction of an oversized record with its original provenance.

AI-Fingerprint: sha256:0c7096201ce6
