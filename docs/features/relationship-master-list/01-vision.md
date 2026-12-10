---
feature: 387
slug: relationship-master-list
phase: po
---

# Relationship master list

**Feature:** [#387](https://github.com/jamiemitchellconsultants/division-ontology/issues/387), started from the parked side issue [#205](https://github.com/jamiemitchellconsultants/division-ontology/issues/205) of [#198](https://github.com/jamiemitchellconsultants/division-ontology/issues/198)

## Problem

Source knowledge graphs make claims that join two things with a relationship, but the division has no governed list of the relationships those claims may use. Any relationship IRI passes today, so nobody can tell what a relationship means, whether two repositories mean the same thing by it, or which way a change travels along it. Impact assessment (#198) follows a relationship only where the division says which way impact flows. Without a list, it falls back to assuming subject-to-object and reports a gap on every assessment. Tools that build source graphs from other material, such as the Confluence ontology import, cannot offer graph claims at all. Their owner teams have nowhere governed to take a relationship from, and no route to ask for a missing one. Supplying repositories need a published list they can read at a known commit, with a definition and an impact direction for every relationship. They also need a fork-and-pull-request route to propose additions that division stewards decide, and a test list to rehearse against before real use. This repository is also a template that other divisions are created from, so the list must serve any consumer through a documented contract, without tying a division to one consumer or leaving it unable to change its own list.

## Users

- **Division steward** (the logins in `division.json`, today `jamiemitchellconsultants` and `james-mitchell-ba`): reviews proposed relationships, approves the starter set, and retires relationships that should no longer be used. Stewards already approve shared terms. This feature adds no new role.
- **Supplying repository owner team:** the team that owns a source graph, such as a Confluence group repository built by confluence-ontology-import or a code repository using the ontology kit's source graph. It picks relationships from the list for its claims and, when none fits, drafts a proposal and submits it by fork and pull request. It needs to see that pull request's URL and state until the stewards decide.
- **Consuming tool and its maintainers:** software that reads the list at a commit through its documented contract. There are two known today. One is the Graph phase and gate of [confluence-ontology-import](https://github.com/jamiemitchellconsultants/confluence-ontology-import) (feature #3 there), which is waiting for this list. The other is this repository's impact assessment engine from #198, which already reads a provisional location. Neither is a dependency of the template, and more may follow.
- **Division maintainer using the template:** creates their own division repository from this template, and may change its relationship list, starter set, stewards or other files without needing anything from a consuming tool.
- **Assessor** (architect or analyst using #198): does not read the list directly, but every impact path they see depends on its impact directions.

## Outcomes and measures

1. **Consumers can find, pin and read the list.** Measure: using only the documented location and the GitHub contents API at a named commit, a reader retrieves the list and validates it against the documented format, whose version is part of the file. The impact engine from #198 reads the same list at the catalog commit, either at the location ADR 0032 set or at a new one recorded in an ADR that supersedes 0032. For the same inputs, `dist/catalog.json` is byte-identical before and after this feature.
2. **Every relationship is complete and unambiguous.** Measure: every entry has a name, a stable IRI, a definition and an impact direction. The name uses only letters, digits, hyphen and underscore, so a supplier can use it as a local relationship name in its kit source graph. The impact direction is one of object affects subject, subject affects object, both or none, and none is a reviewed decision, not a gap. A check fails any entry that lacks one of these, has an invalid name, duplicates a name or IRI, or reuses a retired name or IRI. A reviewed starter set of real relationships passes the same check.
3. **A supplier can propose a relationship and follow it to a decision.** Measure: a pull request from a fork of another repository that adds one documented proposal runs the same checks. It cannot merge without current approval from a division steward. Its URL and state (open, merged or closed) are all the supplier needs to know where the proposal stands. The proposal's required content is documented where suppliers can find it.
4. **Retiring a relationship never breaks a pinned reader, and consumers can rehearse against a test list.** Measure: a retired entry stays in the list, marked retired, optionally naming its replacement. A reader at an earlier commit still sees it as current. The check refuses deleting an entry or reusing its name or IRI. A small test list, in the same format, is published at a documented, fixed location separate from the real list, and any consumer's live acceptance can read it at a commit. Its entries never appear in the real list.
5. **A division made from the template stays free to change its own list, and depends on no consumer.** Measure: no code, check, workflow, test or required step in this repository names confluence-ontology-import or its skills, or needs any consuming tool to exist. A division created from the template can replace its starter set, or start with no real relationships, and change its stewards, and its own checks still pass. The list's contract is documented for consumers in general, not for one of them.

## Scope

- The relationship master list itself: its location, its documented and versioned format, and a reviewed starter set of real relationships.
- A definition and an impact direction for every relationship, with none as an allowed, reviewed value.
- The proposal route: what a proposal contains, submission by fork and pull request, checks that run on it, and division steward approval.
- Retirement, with an optional replacement, and the rule that names and IRIs are never deleted or reused.
- A published test list for any consumer's acceptance runs.
- Keeping the list, its checks and its documentation consumer-neutral and changeable in divisions created from the template.
- Keeping the #198 impact engine working against the list, by keeping or explicitly superseding ADR 0032.
- Documentation for suppliers, stewards and consumers.

## Out of scope

- Any change to how `dist/catalog.json` is published. confluence-ontology-import's Join phase depends on its current form.
- Changes to confluence-ontology-import, including its adapter, drafting of proposals, or Graph gate. That repository reads what this one publishes.
- Hard dependencies between this repository and confluence-ontology-import or its skills, in either direction: no code, check, workflow or test here calls, vendors or requires them.
- Changes to the ontology kit or its graph schema.
- Proposal routes other than fork and pull request, such as an issue form.
- Deleting relationships or reusing their names or IRIs.
- A new steward role or a separate steward list for relationships.
- Inferring relationships, or treating two relationships as the same because their names match.

## Research

- **The #198 impact engine already reads a provisional list.** ADR 0032 places it at `relationships/master-list.json`, read at the catalog commit and identified by that commit and the file's SHA-256. The engine relies only on `schemaVersion` (1) and on each entry's `iri` and `impact`, which is one of `subject-to-object`, `object-to-subject`, `both` or `none`. It ignores other fields and fails packaging on an invalid file. With no file, it assumes subject-to-object and reports a `no-relationship-master-list` gap. No file exists yet. Sources: `docs/adr/0032-pin-the-relationship-master-list-to-the-catalog-commit.md`, `src/c4/master-list.mjs`, `test/impact-master-list.test.mjs`, B6 to B10 in `docs/features/generalise-impact-assessment/02-behaviours.md`.
  - *Implication:* there are two consumers, not one. ADR 0032 says #205 may add fields and decide the review rules, but it must keep that location and those four impact values or supersede the ADR. The four values already match the PO's choice of a required direction with none allowed.
- **The two consumers identify a relationship differently.** The impact engine matches a claim to a list entry by the claim's full relationship IRI. confluence-ontology-import's design writes claims with the relationship name as a local name under the group's own namespace, because the kit's source graph accepts only IRIs under its `:`, `kit:` and `rdfs:` prefixes. A claim in a group graph would therefore carry the group's IRI, not the division's, and today's engine would report it as unlisted. Sources: `src/c4/graph.mjs`, the impact corpus fixtures in `test/impact-corpus/`, and confluence-ontology-import's behaviours B27 and B31 and design (private, summarised only).
  - *Implication:* the analyst must decide how a claim's relationship is tied to exactly one list entry without inferring it from a matching name alone, which the governance rules forbid for concepts. The answer must work for any supplier, not only for confluence-ontology-import. This is the main open question for the next phase.
- **confluence-ontology-import has deferred its Graph phase until this list exists.** Its ADR 0005 (proposed, 8 December 2026) reads the list only through one adapter, from the primary division at the commit its gate reads, and leaves the location and format to this repository (its U17). Its gate fails a `planned` Graph when the list is unavailable (B84) and fails any claim whose relationship is not on the list (B31). A missing relationship becomes a drafted proposal, and its claim is held until that proposal's pull request merges (B28, B62). Live acceptance needs a test list (B82). Source: confluence-ontology-import `docs/adr/0005-graph-and-join-are-deferred-behind-the-delivery-scope.md` and `docs/features/confluence-ontology-import/02-behaviours.md` on its build branch (private, summarised only).
  - *Implication:* merging a proposal is what accepts it for that consumer, and a closed pull request is a rejection. Outcomes 3 and 4 meet these needs through the general contract, without this repository depending on that tool (outcome 5).
- **Steward review machinery already exists, but not for a list.** CODEOWNERS names both stewards for `core/`, `links/`, `sources.json`, `division.json` and other governed paths. The `merge-policy` check, which runs on `pull_request_target` and so on fork pull requests, requires current steward approval only for `sources.json`, `division.json` and the generated `dist/` files. Sources: `.github/CODEOWNERS`, `src/merge-policy.mjs`, `.github/workflows/merge-policy.yml`, `GOVERNANCE.md`.
  - *Implication:* the architect can extend the existing ownership and merge policy to the list's location rather than build a new review route. Fork pull requests are already supported.
- **Source graphs today use kit relationships and test IRIs.** Fixture graphs use `kit:contains` and `kit:communicates-with`, and the impact corpus uses relationships under `https://example.test/rel#`, such as `governs`, `uses` and `affects`. The core ontology defines no relationship properties. Sources: `test/`, `core/ontology.ttl`.
  - *Implication:* the starter set should probably cover the kit's own relationships, so C4 graphs gain defined impact as soon as the list is published. The analyst should confirm.

- **Governed vocabularies retire terms rather than delete them, and a change of meaning gets a new term.** The OBO Relation Ontology marks a retired relation deprecated, keeps its definition, and names an exact replacement ("term replaced by") or a partial one ("consider"). It requires one non-circular definition per relation and takes requests by GitHub issue and fork pull request, with two editors approving. schema.org moves retired terms to an "attic", where they still resolve, and links each to its replacement with `supersededBy`. Dublin Core keeps term URIs stable. It fixes typos in place and gives any change that would alter machine processing a new URI. Sources: [RO contributing guide](https://raw.githubusercontent.com/oborel/obo-relations/master/CONTRIBUTING.md), [OBO principle 6, textual definitions](https://obofoundry.org/principles/fp-006-textual-definitions.html), [OBO principle 19, term stability](https://obofoundry.org/principles/fp-019-term-stability.html), [schema.org, how we work](https://schema.org/docs/howwework.html), [schema.org supersededBy](https://schema.org/supersededBy), [DCMI namespace policy](https://www.dublincore.org/specifications/dublin-core/dcmi-namespace/).
  - *Implication:* this supports outcome 4 as chosen: retire, optionally name a replacement, and never reuse. The analyst should decide two things. One is whether a retirement also records a reason and a partial ("consider") replacement. The other is which changes count as editorial, such as fixing a definition's wording, and which need a new entry.
- **Published vocabularies are versioned by release, and consumers pin a release.** RO tags dated GitHub releases whose files never change. schema.org publishes machine-readable files of current terms, and of all terms including retired ones, with release snapshots. OWL provides `owl:deprecated`, `owl:versionInfo` and a version IRI. None of these publishes a small test vocabulary. Sources: [OBO principle 4, versioning](https://obofoundry.org/principles/fp-004-versioning.html), [RO releases](https://github.com/oborel/obo-relations/releases), [schema.org developers](https://schema.org/docs/developers.html), [OWL 2 structural specification](https://www.w3.org/TR/owl2-syntax/).
  - *Implication:* pinning by commit, which both consumers already do, does the job of a release. The format's own version is separate from the list's content and changes only when the shape changes. The test list in outcome 5 has no precedent to copy.
- **No established vocabulary records impact direction explicitly. Direction is implied by the relationship's name.** A UML dependency means a change to the supplier may require a change to the client. OSLC requirements links are named from the subject's side, such as `affectedBy` and `validatedBy`. SPDX names inverse pairs explicitly, such as `DEPENDS_ON` and `DEPENDENCY_OF`. Sources: [UML dependency relationships (IBM)](https://www.ibm.com/docs/SS8PJ7_9.7.0/com.ibm.xtools.modeler.doc/topics/cdepend.html), [OSLC RM 2.1 vocabulary](https://docs.oasis-open.org/oslc-domains/oslc-rm/v2.1/cs01/part2-requirements-management-vocab/oslc-rm-v2.1-cs01-part2-requirements-management-vocab.html), [SPDX 2.3 relationships](https://spdx.github.io/spdx-spec/v2.3.1/relationships-between-SPDX-elements/).
  - *Implication:* an explicit impact direction is new but defensible, and it must be defined relative to subject and object so it never depends on how a name reads. The analyst should decide whether inverse pairs are allowed. If they are, an inverse carries the mirrored direction.

## In the PO's own words

This section records what was said, not what was decided. The sections above it are the vision.

1. Start the feature that division-ontology#205 asks for: the division's relationship master list.

   Background:
   - #205 is a parked side issue of #198 (now closed). It says the division needs a relationship master list: the relationship words that source graph claims may use, each with a definition and an impact direction (whether a change to the object affects the subject, the reverse, both or neither). Supplying repositories propose additions by fork and pull request, and division stewards review them. It needs its own feature with its own vision.
   - A consumer is waiting on it: the Graph phase of jamiemitchellconsultants/confluence-ontology-import (feature #3 there). Its Graph phase can't be used until this list is published. That repository's ADR 0005 deliberately leaves the list's location and format to this repository.

   What the consumer needs from the list (record these as stakeholder needs in the vision; don't treat them as decisions already made):
   1. A fixed, documented location in this repository, readable through the GitHub contents API at a given commit, and a documented, versioned file format.
   2. For each relationship: a name, a stable IRI and a definition. #205 adds an impact direction.
   3. Names that are simple identifiers (letters, digits, hyphen, underscore), so a consumer can use them as local relationship names in the ontology kit's source graph. The kit's graph accepts only IRIs under its ":", "kit:" and "rdfs:" prefixes, so a consumer can't put this division's IRIs into its graph directly.
   4. A review route for additions: a supplying repository drafts a proposal and submits it by fork and pull request, stewards decide, and the proposal's pull request URL and status are visible to the supplier.
   5. A small published test or fixture list, so consumers can run live acceptance against it.

   Open questions for the vision: who the stewards are; how relationships are versioned, renamed or retired, and what happens to claims that use a retired one; whether the impact direction is required for every relationship; and whether the list lives in dist/ next to dist/catalog.json.

   Don't change anything about how dist/catalog.json is published: confluence-ontology-import's Join phase already depends on its current form.

2. Do not create or require hard dependencies between division-ontology and the confluence-import-ontology skills. A user creating their own repo from this template may want freedom to change their repo.
