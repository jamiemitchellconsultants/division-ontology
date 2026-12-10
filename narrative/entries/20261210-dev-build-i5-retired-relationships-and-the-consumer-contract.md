---
date: 2026-12-10
slug: dev-build-i5-retired-relationships-and-the-consumer-contract
title: "[Dev] Build I5: retired relationships and the consumer contract"
summary: "- A retired relationship is still followed in its listed direction, and each trace reports it once as a `retired-relationship` gap."
kind: product
status: accepted
sequence: 2026-12-10T16:20:46.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/412; merge commit 08e334608f9d8a5c8e64c03dfffbe162eaad3dad"
---

## Context

A relationship in the master list can be retired, but the impact engine treated a retired entry exactly like a current one. Retired entries stay in the list with their direction unchanged (ADR 0057), so following them is right, but nobody reading a trace could see that a source still uses a relationship the stewards have retired. Separately, the consumer contract in `docs/relationships.md` had grown section by section across the increments, with no single entry point for a tool that reads the list.

## Decision

- A retired relationship is still followed in its listed direction, and each trace reports it once as a `retired-relationship` gap. The gap gives the entry's IRI, `replacedBy` when the entry names a replacement, the nodes where the relationship was met, and the count of distinct assertions (B20).
- Retired gaps come straight after the `unlisted-relationship` gaps and before the term gaps. The in-memory trace (`Paths.Read`) and the windowed trace (`Paths.TraceAsync`) give byte-identical results; the windowed parity theory gains a `retired` case.
- `docs/relationships.md` opens with a `## For consumers` checklist that links each part of the contract: location, format and versions, resolution and declarations, entries, and proposals. It states that the document is the contract and that a division changing its lists or rules updates the document in the same pull request (B27). It names no particular consuming tool.
- `README.md` links `docs/relationships.md` as the relationship master list contract.

## Consequences

People who read traces can now see where a source still uses a retired relationship, and which relationship replaces it, without any change to the impact direction it is followed in. A consumer has one document to read and pin. A test checks that the contract keeps every section and term it promises, so it cannot quietly shrink. With I5 merged, every task of the detailed plan has been built, and the feature moves to the user phase.
