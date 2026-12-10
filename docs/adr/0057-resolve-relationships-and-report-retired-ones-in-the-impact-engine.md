---
status: accepted
date: 2026-12-10
feature: 387
---

# 0057 — Resolve claim relationships, and report retired ones, in the .NET impact engine

Feature: docs/features/relationship-master-list/

## Context

ADR 0029 has the Node packager verify inputs and the .NET engine assess them, and ADR 0032 has the engine look up an impact by the claim's full relationship IRI. Resolution now also goes through alternative IRIs and declared names (B5). A retired entry is still followed, with a `retired-relationship` gap (B20), and an invalid granted declaration is reported (B6). The workspace and the command line must render identical Markdown for the same inputs (`generalise-impact-assessment#B23`).

## Decision

- **Impact input.** Each source in the impact input gains `relationshipNamespace`, the declared N for this division, only when there is a valid declaration. A source whose granted declaration file is invalid gets `relationshipDeclaration: "invalid"` instead. Both keys are omitted otherwise, so existing fixtures stay byte-identical. Key order stays the contract that ADR 0029 describes.
- **`MasterList` (.NET).**
  - It builds three lookups from the packaged list: IRI to entry, alternative IRI to entry, and name to entry.
  - `Resolve(sourceId, relationshipIri)` applies the B5 rule, in this order: the entry's IRI, an alternative IRI, then the source's declared namespace followed by an exact name.
  - It returns the entry, or null for an unlisted relationship.
  - `Impact` is kept, now implemented over `Resolve`.
- **Paths.** Where a step resolves to a retired entry, it follows that entry's direction and records a fact. The gap builder emits one `retired-relationship` gap for each retired entry, with its replacement, the nodes where it was met and the count of assertions. `invalid-relationship-declaration` is emitted once for each affected source. Both are new AssessmentGap codes, rendered by the shared Markdown renderer.
- **Packaging validation.** `src/c4/master-list.mjs` validates the list with `src/relationships.mjs` (ADR 0055), so an invalid list fails packaging, as before.

## Consequences

- Every path into the engine (the command line, snapshot import and replay) resolves claims the same way, so B23's byte-identical Markdown still holds.
- Impact models stored before this feature were built without declarations or the new lookups. The developer must make sure that an assessment never uses such a model with the new rule. It can derive the lookups when the model is loaded, or rebuild the model through ADR 0036's repair route. There is no model format version today to signal this.
- Consumers outside this repository implement the same rule from `docs/relationships.md` (B27). This engine is a reference implementation, not a dependency.

## Alternatives considered

- **Resolve in Node and rewrite each assertion's relationship IRI before packaging.** The packaged graph would no longer show what the source said, and evidence would cite a rewritten claim. Rejected.
- **Resolve in both Node and .NET.** Two implementations would drift. Rejected.
