---
date: 2026-12-03
slug: docs-feature-amend-graph-layout-architecture-for-b30-and-q9-308
title: "docs(feature): amend graph layout architecture for B30 and Q9 (#308)"
summary: "- The relationship fingerprint covers every relationship a held entity has in the arrangement's direction, published or contributed, under the default unavailable-endpoint rule."
kind: product
status: accepted
sequence: 2026-12-03T15:50:05.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/340; merge commit 8740c9fbaedb725352c918330ae7dcc1a0cce248"
---

## Context

B30 shows the change notice when a saved entity is gone or a relationship a saved entity has in the arrangement's direction is added or removed, including links to newly published neighbours. ADR 0050 fingerprinted only relationships between saved entities. Q9 defines a saved viewport as the centre point and zoom, which ADR 0049 and the architecture didn't say. ADR 0050 also claimed it could leave missing entities out of a saved hash, which a single hash can't do.

## Decision

- The relationship fingerprint covers every relationship a held entity has in the arrangement's direction, published or contributed, under the default unavailable-endpoint rule. It's compared on the last open page only when every held entity is still available. Otherwise the change is reported without comparing.
- A saved viewport is the graph point at the centre and the zoom, restored the same way at any window size, normal or maximised.
- Rejected: keeping the fingerprint to relationships between held entities, because it misses new neighbours that Outcome 4 requires the notice to report.

## Consequences

- Saving and the last open page run one aggregate over every held entity's relationships. A hub can add thousands. The acceptance harness times both on the large fixture, and the developer may store a fingerprint per entity if either is slow.
- Hub-centred arrangements may show the change notice often, which is accepted.
- The plan can now be written against B30 and Q9.

---

AI-Fingerprint: sha256:c1750a32170b

🤖 Generated with [Claude Code](https://claude.com/claude-code)
