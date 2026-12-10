---
feature: 387
slug: relationship-master-list
phase: analyst
sources: [01-vision.md]
---

# Relationship master list — behaviours

[Feature #387](https://github.com/jamiemitchellconsultants/division-ontology/issues/387) · [Analyst Behaviours #389](https://github.com/jamiemitchellconsultants/division-ontology/issues/389)

The scenarios follow the five outcomes in the [vision](01-vision.md) and the product owner's handoff on #387. Behaviours of the impact assessment feature are named `generalise-impact-assessment#B<n>`. They carry on unchanged unless a behaviour here says otherwise.

A **RelationshipMasterList** (the **list**) is one file in the division repository. It holds the division's **RelationshipEntry** records, current and retired, and states the version of its format. Each entry has:

- a **name**: starts with a letter, uses only letters, digits, hyphen and underscore, and is at most 64 characters;
- an **IRI** under the division's namespace (from `division.json`);
- a **definition**;
- an **ImpactDirection**, one of these four:
  - `subject-to-object`: a change to the subject may affect the object;
  - `object-to-subject`: a change to the object may affect the subject;
  - `both`;
  - `none`: a change on either side does not travel along this relationship. This is a reviewed decision, not a gap;
- a **status**: `current` or `retired`;
- optionally, **alternative IRIs**: other IRIs that stewards have reviewed as meaning exactly this relationship, such as `kit:contains`;
- when retired, optionally a **replacement** (a current entry's name) and a **reason**.

A claim's relationship IRI **resolves** to an entry in one of three ways (U1):

1. the IRI is the entry's IRI;
2. the IRI is one of the entry's alternative IRIs;
3. the claim's source has a **RelationshipNameDeclaration** naming this division, and the IRI is the declared namespace followed by the entry's name.

A relationship that resolves in none of these ways is **unlisted**. A matching name alone never resolves.

## Behaviours

### Outcome 1 — Consumers can find, pin and read the list

#### B1 — The list is read at a commit from its documented location (P1)

**Given** a commit of the division repository that contains the list, **when** a reader requests the documented path through the GitHub contents API with that commit as the ref, **then** it receives the list's file, and the file states its format version.

- The same path and ref always return the same bytes (Q3).
- At a commit with no list, the same request returns not found. A reader treats that as "no list", never as an empty list.

#### B2 — The format is documented, and its version changes only with its shape (P1)

**Given** the documentation of the list format, **when** a consumer reads it, **then** it describes every field, the name rules, the four impact directions, the statuses, the resolution rule and the format version.

- Adding an optional field that readers may ignore keeps the format version.
- Removing or renaming a field, or changing what a value means, increases the format version, and the documentation records what changed between versions.
- The first published format is readable by a reader that relies only on `schemaVersion` 1 and each entry's `iri` and `impact`, as `generalise-impact-assessment` ADR 0032 describes (Q4).

#### B3 — The impact engine reads the published list (P1)

**Given** a published list at the catalog commit, **when** the impact engine traces paths, **then** it reads that list from its documented location. It applies `generalise-impact-assessment#B6` to `#B8` with the entry each relationship resolves to under the resolution rule (B5), and identifies the list by catalog commit and SHA-256 as `#B10` does.

- If the documented location differs from the one ADR 0032 set, an ADR of this feature supersedes 0032. A list that is present but invalid fails packaging, as today.
- With no list at the catalog commit, `generalise-impact-assessment#B9` applies unchanged.

#### B4 — The catalog is unchanged (P1)

**Given** the same core, sources and links, **when** the catalog is built before and after this feature, **then** `dist/catalog.json` is byte-identical. The list never appears in `dist/catalog.json`.

#### B5 — A claim's relationship resolves to at most one entry (P1)

**Given** a list with the current entry `depends-on`, whose alternative IRIs are empty, and the entry `contains`, whose alternative IRIs include `kit:contains`, **when** claims are resolved, **then**:

- a claim using the IRI of `depends-on` resolves to `depends-on`;
- a claim using `kit:contains` resolves to `contains`;
- in a source whose RelationshipNameDeclaration names this division with namespace N, a claim using N followed by `depends-on` resolves to `depends-on`, and a claim using N followed by `relates-to` is unlisted;
- in a source with no such declaration, a claim using N followed by `depends-on` is unlisted;
- in a source whose declaration names a different division, a claim using N followed by `depends-on` is unlisted for this division.

Matching names is exact and case-sensitive for resolution. Uniqueness checks (B9) are case-insensitive, so two entries can never differ only by case.

#### B6 — A source declares that it uses the division's relationship names (P1)

**Given** a source's RelationshipNameDeclaration (in its `sources.json` entry for a registered source, or in its own declaration file at the root of a granted source's repository, kept apart from `.division-ontology.json`), **when** the declaration is read, **then** the declaration names the division by its namespace and gives the namespace N under which the source writes relationship names. N must be an HTTP IRI. It may not be the core namespace or another source's namespace.

- A registered source's declaration is reviewed with its registration, under steward approval. A granted source's owner declares it without steward approval, as for the rest of the grant.
- An invalid declaration is reported, and that source's relationships are resolved as if it had no declaration. For the same inputs, `dist/catalog.json` is unchanged (B4).
- A source configuration without a declaration stays valid.
- A granted source's `.division-ontology.json` is unchanged by this feature. A division running an older copy of the template ignores the declaration file, so adding one never makes the source invalid there.

### Outcome 2 — Every relationship is complete and unambiguous

#### B7 — Every entry is complete (P1)

**Given** a change to the list, **when** the list check runs, **then** it fails, naming each entry and problem, if any entry has no name, IRI, definition, impact direction or status. It also fails if an impact direction is not one of the four values, or a status is not `current` or `retired`.

#### B8 — Names follow the identifier rule (P1)

**Given** a change to the list, **when** the list check runs, **then** it fails for any name that does not start with a letter, contains a character other than letters, digits, hyphen and underscore, or is longer than 64 characters.

#### B9 — Names and IRIs are unique across current and retired entries (P1)

**Given** a change to the list, **when** the list check runs, **then** it fails if two entries share a name ignoring case or share an IRI. It also fails if an alternative IRI appears on two entries, equals any entry's IRI, or is under the division's namespace. It fails if an entry's IRI is not under the division's namespace or equals the IRI of a term in `core/ontology.ttl`.

#### B10 — A definition says something beyond the name (P1)

**Given** a change to the list, **when** the list check runs, **then** it fails for a definition that is empty, or that equals the entry's name ignoring case, hyphens and underscores. The documented guidance asks for one meaning per entry, stated as what kind of relationship it is and what distinguishes it, without using the name to define itself. Stewards judge that in review.

#### B11 — Only definition wording changes in place, and alternative IRIs may be added (P1)

**Given** a change to the list compared with the base commit, **when** the list check runs, **then** it fails if an existing entry's name, IRI or impact direction changed, or one of its alternative IRIs was removed. It also fails if a retired entry became current again.

- Changing a definition's wording, adding an alternative IRI and retiring a current entry all pass the check. They still need steward approval (B15).
- A change of meaning or direction is made by retiring the entry and adding a new one with a new name and IRI (U3).

#### B12 — The starter set is published (P1)

**Given** this repository after this feature, **when** the list is read, **then** it contains these current entries, each with a steward-approved definition:

| Name | Impact direction | Alternative IRIs | Meaning in brief |
| --- | --- | --- | --- |
| `contains` | `subject-to-object` | `kit:contains` | The subject is a whole of which the object is a part. |
| `communicates-with` | `both` | `kit:communicates-with` | The subject exchanges data or messages with the object. |
| `depends-on` | `object-to-subject` | none | The subject cannot work as intended without the object. |
| `uses` | `object-to-subject` | none | The subject makes use of the object in its own work, without being unable to work without it. |
| `implements` | `object-to-subject` | none | The subject puts into effect the requirement, policy, standard or design the object describes. |
| `governs` | `subject-to-object` | none | The subject sets rules or authority that the object must follow. |
| `owns` | `none` | none | The subject, a person, team or organisation, is accountable for the object. |

The definitions are drafted in the build and approved by a steward in its pull request. The directions above are fixed by this behaviour.

### Outcome 3 — A supplier can propose a relationship and follow it to a decision

#### B13 — A proposal from a fork is checked (P1)

**Given** a fork of the division repository owned by another account, with a branch that adds one entry to the list, **when** it opens a pull request against the division's default branch, **then** the list checks (B7 to B11, B19) run and report every problem on the pull request. The checks need no secrets and no action by a steward to start (Q2).

#### B14 — A proposal says why it is needed, without private evidence (P1)

**Given** the documented proposal guidance, **when** a supplier prepares a proposal, **then** the guidance asks for the entry itself, plus these in the pull request body:

- why no current entry fits;
- one example claim described in general terms;
- whether a near-match was considered.

The guidance warns that the pull request and its fork are public. It never asks for private evidence such as page text, and says that the example may be invented.

#### B15 — A list change merges only with current steward approval (P1)

**Given** a pull request that changes the list, **when** its merge is evaluated, **then** it is allowed only if a division steward listed in `division.json` has approved the current head commit and no steward's latest review requests changes. This holds both before and after the automation setup in `docs/automation-setup.md`.

#### B16 — The pull request's state is the proposal's status (P1)

**Given** a proposal pull request, **when** the supplier looks it up by its URL, **then** its state tells them where the proposal stands:

- open: pending;
- merged: accepted, and the entry is listed from the merge commit;
- closed without merging: rejected.

The documented guidance asks a steward who closes a proposal to give the reason in a comment, and asks them to close rather than leave open a proposal they will not accept.

#### B17 — An inverse or duplicate of a current entry is declined in review (P2)

**Given** a proposal whose meaning is a current entry's meaning reversed, such as `dependency-of` beside `depends-on`, or a synonym of a current entry, **when** a steward reviews it, **then** the documented review guidance tells the steward to decline it and point to the existing entry. A supplier whose claim reads the other way round writes it with subject and object swapped (U5).

### Outcome 4 — Retiring never breaks a pinned reader, and consumers can rehearse

#### B18 — An entry is retired, never deleted (P1)

**Given** a current entry, **when** a steward-approved change retires it, **then** it stays in the list with status `retired`, its name, IRI, definition, direction and alternative IRIs unchanged. It may record a replacement and a reason. A reader at any earlier commit still sees it as current.

#### B19 — Deletion, reuse and bad replacements are refused (P1)

**Given** a change to the list compared with the base commit, **when** the list check runs, **then** it fails if:

- an entry present at the base commit is missing;
- a new entry's name, ignoring case, or IRI equals a retired entry's;
- a replacement names an entry that is missing or retired.

#### B20 — A retired relationship still resolves, with a gap (P2)

**Given** a claim whose relationship resolves to a retired entry, **when** the impact engine traces paths, **then** it follows the entry's impact direction as for a current entry, and the result reports one `retired-relationship` gap for each retired entry met. The gap names the entry, its replacement if any, the nodes it was met at and the number of assertions. The list's guidance says that new claims must not use a retired entry.

#### B21 — A test list is published apart from the real list (P1)

**Given** this repository, **when** a consumer reads the test list from its documented path at a commit, **then** it is in the same format and passes the same checks. It contains at least:

- one current entry for each impact direction;
- one current entry with an alternative IRI;
- one retired entry with a replacement;
- one retired entry without one.

The check fails if any name, ignoring case, or any IRI appears in both the test list and the real list.

#### B22 — The test list is never mistaken for the real list (P1)

**Given** the test list, **when** the impact engine packages a snapshot, **then** it never reads the test list as the division's list. The test list's entries are never used to resolve claims, except by a reader explicitly pointed at it.

#### B23 — The test list changes under the same rules (P2)

**Given** a change to the test list, **when** it is checked and merged, **then** B9, B11, B15 and B19 apply to it as they do to the real list, so a consumer's acceptance run pinned to an earlier commit keeps working.

### Outcome 5 — A division made from the template stays free, and depends on no consumer

#### B24 — Nothing here depends on a particular consumer (P1)

**Given** this repository, **when** its code, checks, workflows, tests and required setup steps are searched, **then** none names confluence-ontology-import or its skills, and none needs any consuming tool to exist or be reachable. Documentation may name such a tool only as an example.

#### B25 — A new division chooses its starting list (P1)

**Given** a person creating a division from this template by following [Agents start here](../../agents-start-here.md), **when** they reach the setup choices, **then** they can keep the starter set or start with a list that has no entries. Either way the new division's checks pass on its first commit. From that commit on, B11 and B19 apply to its list.

#### B26 — The list is governed by the division's own stewards (P1)

**Given** a division created from the template with its own stewards in `division.json`, **when** a list change is evaluated, **then** B15 uses that division's stewards, and no login from this repository.

#### B27 — Consumers are given a general contract (P2)

**Given** the consumer documentation, **when** a maintainer of any consuming tool reads it, **then** it describes:

- how to find and pin the list and the test list;
- the format and its versions;
- the resolution rule and the RelationshipNameDeclaration;
- what each status and impact direction means;
- how to submit and follow a proposal.

It is written for consumers in general. A division that changes its list's location or rules updates this documentation in the same pull request.

## Quality attributes

| Id | Statement and measure | Serves |
| --- | --- | --- |
| Q1 | **Check speed.** The list checks on a list of 1,000 entries, together with a test list, finish within 30 seconds on a standard GitHub-hosted runner, measured from the start of the check step. | Outcomes 2, 3 |
| Q2 | **Safe checks on fork pull requests.** Checks on a pull request from a fork run with read-only repository permissions and no secrets. No step that holds a write token or a secret runs code or scripts from the pull request's branch. | Outcome 3 |
| Q3 | **Deterministic reading.** Reading the list or the test list at the same commit gives identical bytes every time, so its identity (commit and SHA-256) is stable. Building and checking never rewrite the list. | Outcomes 1, 4 |
| Q4 | **Compatibility with the impact engine's first reader.** Every list this feature publishes passes the validation in `src/c4/master-list.mjs` as it was before this feature: `schemaVersion` 1, a unique `iri` on each entry, and one of the four `impact` values. | Outcome 1 |
| Q5 | **Public by design.** The list, the test list, the proposals and their discussion are public. The documentation says so where suppliers start a proposal, and no part of the review route needs private content. | Outcome 3 |
| Q6 | **Readable documentation.** The format, proposal and consumer documentation is plain Markdown that renders on GitHub. Every rule is given in text, never only in a diagram, an image or colour. | All |

## Uncertainties

| Id | Question | Decision or deferral |
| --- | --- | --- |
| U1 | How is a claim's relationship tied to exactly one entry, when the kit's graph cannot hold division IRIs and governance forbids matching by name alone? | **User:** the source declares it. A RelationshipNameDeclaration in the source's division configuration makes `<declared namespace><name>` resolve. The entry's own IRI and its steward-reviewed alternative IRIs also resolve. Anything else is unlisted (B5, B6). |
| U2 | What happens to claims that use a retired entry, and to impact paths through them? | **User:** they still resolve and are followed in the entry's direction, with a `retired-relationship` gap naming any replacement. New claims must not use a retired entry (B20). |
| U3 | Which changes are made in place, and which need a new entry? | **User:** only definition wording changes in place, with steward approval, and alternative IRIs may be added. Name, IRI and direction never change. A change of meaning or direction retires the entry and adds a new one (B11). |
| U4 | What is in the starter set? | **User:** the two kit relationships with their kit IRIs as alternatives, plus `depends-on`, `uses`, `implements`, `governs` and `owns`, covering every impact direction (B12). In review, the user confirmed that the seven are enough for day one, keeping `uses` and `depends-on` as separate entries. |
| U5 | Are inverse pairs allowed? | **Analyst's call:** no. Each meaning is listed once, and a claim reverses subject and object instead. Stewards decline inverses and synonyms in review (B17). Not checked mechanically, because meaning cannot be compared by a check. |
| U6 | Does a retirement record a reason and a partial ("consider") replacement? | **Analyst's call:** an optional reason and an optional exact replacement only (B18). A partial replacement is deferred: it can be added later as an optional field without changing the format version (B2). |
| U7 | Does the declaration live in the kit's source graph, or in the source's division configuration? | **Analyst's call:** outside the kit's graph (B6). The kit's graph cannot name the division, and changing the kit is out of scope. The declaration names the division, because a granted source's files are read by every division it is granted to. Where a granted source keeps it was changed by U21. |
| U8 | Do name matches for resolution ignore case? | **Analyst's call:** no, resolution is exact. Uniqueness ignores case, so no two entries can differ only by case (B5, B9). |
| U9 | Does the division enforce the list on its sources when it syncs the catalog? | **Analyst's call:** no. Enforcing it would change what the catalog publishes, which the vision rules out. The list is enforced by its consumers, such as the impact engine (B8 gap) and any supplier's own gate. Deferred as out of scope. |
| U10 | What must a proposal contain, given that suppliers' evidence may be private? | **Analyst's call:** the entry, why nothing fits, one example claim in general terms and any near-match considered. No private evidence, and the example may be invented (B14, Q5). |
| U11 | How does a template division start without the starter set, when deleting entries is refused? | **Analyst's call:** the choice is made at division creation, before the division's first commit, so nothing is deleted afterwards (B25). After that, the division owns its repository and can change any rule through its own reviewed pull requests. |
| U12 | Must the entry IRI follow a particular pattern under the division namespace? | **Deferred to the architect.** Behaviours require only that it is under the division's namespace, unique, never changed, and not a core term's IRI (B9). |
| U13 | Where do the list and the test list live, and in what file format? | **Deferred to the architect,** as the vision says. Constraints: readable through the contents API at a commit (B1), `dist/catalog.json` unchanged (B4), ADR 0032 kept or superseded (B3), and compatible with its first reader (Q4). |
| U14 | Is a proposal pull request limited to the list? | **Deferred to the architect.** The merge policy already separates authored and generated changes. The architect decides whether a list change may share a pull request with other authored changes. |
| U15 | Do other `dist/` files change? | **Analyst's call:** B4 fixes only `dist/catalog.json`, as the vision does. If the architect wants the list in any other generated file, they record it in an ADR. |
| U16 | Should the impact engine refuse a claim that resolves through an alternative IRI that a later commit removed? | **Analyst's call:** not applicable, because removing an alternative IRI is refused (B11). |
| U17 | What does a supplier do in practice when no entry fits a claim: wait for the proposal to merge, use a near-match, or something else? | **User: deferred, deliberately left open.** No behaviour prescribes it and no test covers it. It will be revisited from live feedback. Each consuming tool decides for itself (B24). |
| U18 | Does a granted source's owner add a RelationshipNameDeclaration alone, or must stewards see or approve it? | **User:** the owner declares alone, as for the rest of the grant. No steward review or notification is needed (B6). |
| U19 | Can a live division remove an entry that no claim has ever used? | **User:** no. Retiring is enough. Unused entries are retired like any other, stay visible as retired, and their names and IRIs are not reused (B18, B19). |
| U20 | What happens to a proposal that no steward reviews for a long time: an expected review time, reminders, or a stale state? | **User: deferred, deliberately left open.** No behaviour prescribes it and no test covers it. It will be revisited from live feedback. An open pull request stays pending (B16). |
| U21 | Does a granted source keep its declaration in `.division-ontology.json`, which today rejects unknown keys in every division the source is granted to, including divisions on an older copy of the template? | **User,** during the architect phase on 10 December 2026: in its own file, so `.division-ontology.json` and older divisions are unaffected. B6 was edited in place, without pushback, at the user's instruction. |

## Terms

This feature adds these shared ontology terms to `core/ontology.ttl`. They are defined at the top of this page:

- **RelationshipMasterList**;
- **RelationshipEntry**;
- **ImpactDirection**;
- **RelationshipNameDeclaration**;
- **RelationshipProposal**: a pull request that adds an entry, or changes one in the ways B11 allows, decided by division stewards;
- **TestRelationshipList**: the published list of test entries for consumers' acceptance runs (B21).

It reuses ImpactAssessment, ImpactPath and AssessmentGap from `generalise-impact-assessment`, and the impact direction values of its ADR 0032. Its new gap code is `retired-relationship` (B20).
