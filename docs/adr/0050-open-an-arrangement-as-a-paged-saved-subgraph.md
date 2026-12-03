---
status: accepted
date: 2026-12-03
feature: 305
---

# 0050 — Open an arrangement as a paged saved subgraph

Feature: docs/features/rearrange-and-save-graph-layout/

## Context

Opening an arrangement must draw every saved entity that is still available at its saved position (B14, Q9), including entities several hops away and outside the expansion area, together with the relationships between them. The first view must be no more than 10% slower than automatic placement of the same entity (Q1). The reader must be told when the arrangement's entities, or their relationships in its direction, have changed since the save, and how many saved entities are gone (B30). The explorer today loads only by one-hop traversal from loaded nodes (ADR 0045), which would reach distant saved entities only after many round trips, and would not draw relationships between saved entities that are never expanded.

## Decision

A new open route resolves an arrangement's held entities on the server, in pages:

- `POST /api/arrangements/{id}/open` and, for the entity route, `POST /api/arrangements/open` with a focus key.
- Held entities are ordered by distance from the focus's saved position and split into pages of about 200.
- Each page returns the available entities, with the same records traversal returns; the relationships between that page's entities and the entities of the same or earlier pages; and the keys no longer available.
- The first page also returns the arrangement record. On the entity route it also returns the picker entries and which view B13 chooses.
- The last page returns the change flag and the count of unavailable keys.
- A cursor carries the arrangement id and version, the page index and the active snapshot id. A snapshot change between pages marks the open out of date, as for traversal cursors (ADR 0020).

The change flag reports only changes to the arrangement's own entities. It is set when any held key is unavailable, or when the relationships that held entities have in the arrangement's direction differ from those at save time, including a new link to a newly published neighbour. Each save stores a relationship fingerprint: a hash of the sorted identities of every relationship that a held entity has in the arrangement's direction, published or contributed, following the default unavailable-endpoint rule. When every held entity is still available, the last page recomputes the fingerprint and compares it with the saved one. When any is unavailable, the flag is set without comparing. The user decided, at architect review and in the analyst amendment on 3 December 2026, that a new snapshot, an annotation or a change elsewhere that leaves those relationships alone is not a change, because every catalog sync activates a new snapshot (U31). On the entity route the browser sends the open request and the usual one-hop request together, and uses the one that applies, so entities without arrangements open as fast as before.

## Consequences

- One request draws the focus and its nearest saved neighbours. Later pages fill outwards.
- Relationships between saved entities appear even when those entities are never expanded.
- The server needs a query for the relationships among a set of keys, alongside traversal. It applies the same read permissions and unavailable-endpoint rules.
- Saving and the last open page each run one aggregate over every relationship the held entities have in the arrangement's direction. A busy hub can contribute thousands of relationships. The acceptance harness times saving and the last page on the reference large fixture. If either is too slow, the developer may store a fingerprint per held entity, so that only changed entities need hashing.
- Arrangements centred on a busy hub may show the change notice often, because any new relationship on the hub counts. This is accepted.
- Label or description changes to held entities do not set the flag. The picture's entities and relationships are unchanged.
- After the last page, expansion continues from the loaded graph exactly as in #277.

## Alternatives considered

- **Fingerprint only the relationships between held entities.** This was the first version of this decision. It misses newly published neighbours, which the vision's Outcome 4 measure requires the notice to report (U31).
- **Flag any new snapshot, or any later contribution touching a held entity.** Every catalog sync activates a new snapshot, so almost every older arrangement would say it had changed, and the message would become noise.
- **Walk the graph from the focus with one-hop traversal until every saved entity loads.** No new endpoint, but distant entities arrive late, and the walk can stop at the loaded-graph cap before it reaches them.
- **Store the saved relationships and resolve them by id.** It would miss relationships added between saved entities since the save, and would duplicate traversal's availability rules.
- **Resolve every saved entity in one response.** A large arrangement could exceed the response byte budget (ADR 0042), and the first view would wait for the whole set.
