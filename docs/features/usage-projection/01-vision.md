---
feature: 441
slug: usage-projection
phase: po
---

# Publish a usage projection

## Problem

Catalog maintainers decide whether a pattern or technology is Preferred, Allowed or Prohibited without any view of where the estate already uses it. The evidence exists: sources that take part in a division publish knowledge graphs that record their systems, components, dependencies, deployment resources and decisions, each claim pinned to file lines at a commit. But the division publishes only concept vocabulary, so nothing outside a source repository can see that evidence. A maintainer who wants to know "which systems already run this?" has to ask around or read code repository by repository, and the catalog's integration with division ontologies ("division ontology instances feed the catalog") has nothing built on either side. The division needs to publish what its sources' graphs say about usage, in a form the catalog's evidence pipeline can check and cite, without publishing anything a source owner has not agreed to share.

## Users

- **Catalog maintainers and domain authorities** in an architecture catalog, who judge entries and want evidence of practice beside them. They see the projection only through the extract that the confluence-ontology-import converter writes into a group repository, never by reading it directly.
- **Group repository owner teams**, whose member runs the confluence-ontology-import converter locally against a division's published projection and reviews the resulting Export pull request.
- **Source owners**, who decide whether their repository's usage may be published at all, and who need to know exactly what is exposed when they say yes.
- **Division stewards**, who run the division's build, check and scheduled sync, and approve source registrations.

## Outcomes and measures

1. **A maintainer can see which source repositories evidence a technology or pattern.** Measure: in an end-to-end walkthrough on a division copy with at least one opted-in source that has a graph, a usage fact about that source reaches a catalog entry page through the converter, citing the source repository at its full commit and line range, with no manual editing on the way.
2. **Every published usage claim can be checked against its source.** Measure: for every record in the projection, a reviewer can open the cited file at the pinned commit and find the claim in the cited lines; the file's recorded content identity and line count match. Acceptance checks every record of the fixture divisions, not a sample.
3. **Nothing is published without the source owner's consent.** Measure: a source that has not opted in contributes no usage records, while still being listed so that its absence is visible and not mistaken for "no usage"; the projection never contains concept definitions or file contents. Both are tested and confirmed in acceptance.
4. **The converter can trust and replay what it reads.** Measure: running the build twice on the same inputs gives byte-identical output; the division check fails when the published projection is stale; a reader that meets an unknown version or field refuses the file rather than guessing.
5. **Gaps stay visible.** Measure: a source whose graph is missing, unreadable or stale is listed with that status, and acceptance shows those states reach the converter rather than disappearing.

## Scope

- A new published projection of usage evidence, read from each opted-in source's knowledge graph at the commit the division already pins for that source, written by the division's build and kept fresh by its check and scheduled sync.
- Per-source opt-in to usage publication, off by default, for both steward-registered and granted sources, with the owner's confirmation required before it is switched on.
- Direct assertions only: claims visible in the lines they cite.
- Enough provenance on every record for a downstream reader to verify and replay it without reading the source repository, including each evidence file's content identity and line count, and each node's identifier and kind so that semantic matching can be added later.
- A versioned, closed format that confluence-ontology-import's division evidence export (confluence-ontology-import#112) can depend on.
- Acceptance on fixture source repositories and on a division copy with at least one opted-in source, because the template's own source list is empty.

## Out of scope

- Any change to the existing published catalog or combined N-Quads output, and anything the existing C4 views and workspace show.
- Inferred claims. They can come later as a new projection version.
- Deciding which architecture topic or catalog entry a fact belongs to, or matching facts to catalog entries. The converter and the catalog own that, and any later semantic match stays a suggestion a maintainer confirms.
- Changing an entry's strength because of usage. Evidence is shown; a maintainer decides.
- Metadata-only sources (division-ontology#425), and importing source graphs into the division (division-ontology#197). The projection is built without waiting for either.
- A push trigger from sources, or any scheduled run of the converter.
- Writing or validating a source's knowledge graph, which InternalOntology owns.

## Research

- **The evidence already exists and is already verified here.** The C4 graph loader in [src/c4/graph.mjs](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/src/c4/graph.mjs) reads a source graph at its pinned commit, checks every evidence record's path, line range, blob id and role (implementation, test, selected document, ontology, deployment), and records each assertion's basis as direct or inferred. It reports a source whose graph is not enabled or absent at the pinned commit as unavailable rather than failing. The projection can reuse it.
- **The division publishes vocabulary only today.** [dist/catalog.json](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/dist/catalog.json) carries schemaVersion 1, the core and each source's concepts with definitions and provenance; it has no usage content. This template's [sources.json](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/sources.json) is empty, so a real check of the feature needs fixture repositories or a division copy.
- **Consent is already the norm for publication.** This repository's [AGENTS.md](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/AGENTS.md) requires the source owner's confirmation before a source's ontology is published to the division's readers. Usage goes further, exposing paths, line ranges and component and dependency names, which is why owner consent is a separate, explicit choice.
- **The consumer has strict needs.** The catalog's extract reader in [scripts/catalog/extract.mjs](https://github.com/jamiemitchellconsultants/architecture-catalog-template/blob/main/scripts/catalog/extract.mjs) refuses unknown or missing manifest fields, accepts one source per extract, requires an evidence kind (reviewed architecture, declared configuration or code) on every citation, and cites a full commit and line range. The converter can only satisfy it if the projection carries file content identity and line counts.
- **A comparable consumer pattern.** The evaluation summarised in [architecture-catalog-template#39](https://github.com/jamiemitchellconsultants/architecture-catalog-template/issues/39) reads a producer's output at an exact commit, checks a digest before use, records commit and digest with every claim, refuses claims whose dependencies fail checks, and publishes no bodies. The same evaluation informs [division-ontology#425](https://github.com/jamiemitchellconsultants/division-ontology/issues/425), which keeps metadata-only sources out of reach until a named owner needs them.
- **Decisions already made.** Jamie settled the shaping questions on 20 December 2026, recorded in the Decisions section of [architecture-catalog-template#39](https://github.com/jamiemitchellconsultants/architecture-catalog-template/issues/39) and in the [task breakdown](https://claude.ai/artifact/3n27kFfLfXpMVW4m7rK8UE): a new projection file with its own version, closed; opt-in per source, off by default; direct assertions only; built independently of #197 reusing the C4 graph loader; node identifiers and kinds kept for later semantic matching.

## In the PO's own words

This section records what was said, not what was decided. The sections above it are the vision.

These are Jamie's words from the issue 39 question round on 20 December 2026, in the order given. Each is shown with the question it answered, in brackets, where the words alone would not make sense.

1. Display in detail the tasks needed.
2. With the goal of asking all the questions first then working autonomously, what questions need settling now? Ask the question, describe the implications, wait for my follow up / answer before the next one.
3. [One group repository per source or per division?] Does the group repo need to be new or can it extend an existing one?
4. A+. It is not the number but wanting to collate by subject area.
5. [Where and how to publish the usage projection: a new dist/usage.json with its own schema version, closed.] A.
6. [Should a source owner have to opt in before usage is published: opt-in per source, off by default.] A.
7. [Which topic each fact goes on: all on the system topic, gaps elsewhere.] A, but I am worried about maintainers actually doing the review though. There needs to be a way to nudge (not a hard block).
8. [How to nudge: PR warnings first, then a weekly digest.] C. Also, I expect I will want to add semantic support later.
9. [Direct claims only, or inferred too: direct only.] A.
10. [Where to record the division hop: group config and Export PR.] A.
11. [Loop guard: Vocabulary and Graph skip division-derived facts.] A.
12. [Who runs the converter: locally only, by an owner team member.] A.
13. [Wait for division-ontology#197 or build the projection independently: independently.] A.
14. [Build a "cited by N source repositories" rollup in the catalog's semantic index and entry page.] A.
15. [How far to go autonomously: run everything up to each review, and carry on when Jamie merges.] A.
