---
feature: 441
slug: usage-projection
phase: analyst
sources: [01-vision.md]
---

# Publish a usage projection — behaviours

[Feature #441](https://github.com/jamiemitchellconsultants/division-ontology/issues/441) · [Analyst Behaviours #443](https://github.com/jamiemitchellconsultants/division-ontology/issues/443)

The scenarios follow the five outcomes in the [vision](01-vision.md) and the product owner's handoff on #441. Behaviours of other features are named `<slug>#B<n>`; they carry on unchanged unless a behaviour here says otherwise.

A **UsageProjection** (the **projection**) is one generated file in the division repository, written by the division build beside the published catalog. It names the division by its namespace, states its format version, carries the SHA-256 of the published catalog it was built with, and lists every participating source, registered and granted, with that source's **SourceUsageStatus** and, where usage is published, its **UsageRecord** entries.

A source's usage is published only when it has given **UsageConsent**: an explicit opt-in recorded in the source's division configuration, off by default.

A **UsageRecord** is one of two things, read from the source's knowledge graph at the commit the published catalog pins for that source:

- an **assertion record**: one direct assertion, with its subject node, its relationship IRI exactly as the source wrote it, its object node and its basis (always direct);
- a **decision record**: one architecture decision node that carries its own evidence (B10).

Every record carries one or more **evidence entries**. An evidence entry has the file's path, its first and last line, the file's git blob id at the pinned commit, the file's line count at that commit, and the evidence role the graph gives it (implementation, test, selected-document, ontology or deployment). A node is carried as its IRI, its label, its kind, the ontology concept it denotes where the graph says so, and, for a decision, its design status.

The **usage kinds** are, by default, the graph kinds `system`, `component`, `dependency`, `deployment-resource` and `decision`. A division can choose its own (B27, U1).

## Behaviours

### Outcome 1 — A maintainer can see which source repositories evidence a technology or pattern

#### B1 — The build writes a projection for every division (P1)

**Given** any division, including one with no sources, **when** the division build runs, **then** it writes the projection beside the published catalog. With no sources, the projection is valid and lists no sources.

- The projection is written on every build, so a reader finds it at every division commit after this feature, whether or not any source has given UsageConsent.

#### B2 — An opted-in source with a readable graph contributes assertion records (P1)

**Given** a source with UsageConsent whose knowledge graph is enabled and valid at the pinned commit, and which has the direct assertion "component `orders-api` depends-on dependency `pg`", **when** the build runs, **then** the projection lists the source with SourceUsageStatus `available` and includes an assertion record whose subject is the `orders-api` node, whose relationship is the source's `depends-on` IRI and whose object is the `pg` node, each node with its IRI, label and kind.

#### B3 — Only assertions that touch a usage kind are included (P1)

**Given** an opted-in source whose graph has direct assertions between nodes of every kind, **when** the build runs, **then** an assertion is included only when its subject or its object is of a usage kind. For example, "source-file `orders.ts` implements component `orders-api`" is included, and "source-symbol `placeOrder` calls source-symbol `charge`" is not.

#### B4 — The relationship is recorded exactly as the source wrote it (P1)

**Given** an assertion whose relationship IRI is `kit:depends-on`, or a source's own IRI, **when** it is projected, **then** the record carries that IRI unchanged. The projection never resolves, renames or merges relationships, and never infers a relationship from a matching name (U9).

#### B5 — Each source is identified so a reader can find its repository (P1)

**Given** a projected source, **when** a reader reads its entry, **then** it finds the source id (`owner/name`), whether it is registered or granted, the repository it was read from, and the full 40-character commit, which is the commit the published catalog records for that source.

#### B10 — An accepted decision is carried even when no assertion names it (P2)

**Given** an opted-in source whose graph has a decision node with its own selected-document evidence and design status `accepted`, and no assertion names that node, **when** the build runs, **then** the projection includes a decision record for it with its label, its design status and its evidence. Decisions with any other design status are carried the same way, with their status, so the reader can tell accepted from proposed, superseded or deprecated.

#### B27 — A division can choose what counts as usage (P2)

**Given** a division whose stewards have listed the graph kinds that count as usage, **when** the build runs, **then** an assertion is included when its subject or object has one of those kinds, in place of the default usage kinds. A division that lists none uses the defaults (B3).

- The choice is the division's, made in a steward-reviewed change, so every source in the division is projected by the same rule. A wider list makes the projection larger; the left-out counts (B9) follow the same list.

### Outcome 2 — Every published usage claim can be checked against its source

#### B6 — Every evidence entry identifies exact file content (P1)

**Given** a projected record, **when** a reviewer reads any of its evidence entries, **then** it gives the path, the first and last line, the file's git blob id and the file's line count, all at the source's pinned commit. The blob id is the one the graph recorded and the build verified against the file at that commit, and the line count is counted from that file.

- A record never carries an evidence entry whose blob id or line range the build could not verify. If the graph's evidence is wrong, the graph is invalid (B16).

#### B7 — Only evidence in covered areas is published (P1)

**Given** an opted-in source whose graph marks some paths `covered` and others `unknown` or `excluded`, and an assertion with evidence in both, **when** the build runs, **then** the record keeps only the evidence entries whose paths the graph marks `covered`. An assertion with no covered evidence left is not included.

- Evidence outside covered areas is a reason to leave that evidence out, never a reason to treat the whole graph as invalid. The build log says how many evidence entries each source had left out this way (U3).

#### B8 — Inferred assertions are never included (P1)

**Given** an opted-in source whose graph has the same subject, relationship and object asserted once as direct and once as inferred, and another assertion that is only inferred, **when** the build runs, **then** the projection includes only the direct assertion. No record has a basis other than direct.

#### B9 — The source's left-out assertions are counted (P2)

**Given** an opted-in source with a readable graph, **when** the build runs, **then** its entry counts the assertions it left out, by reason: inferred, no usage kind, and no covered evidence. The counts let a reader tell "the source has little usage evidence" from "most of the source's graph was left out".

### Outcome 3 — Nothing is published without the source owner's consent

#### B11 — Usage is off by default (P1)

**Given** a registered or granted source whose configuration does not give UsageConsent, **when** the build runs, **then** the projection lists the source with SourceUsageStatus `not-published` and no records, and its graph is not read for the projection.

- A source configuration written before this feature, with no consent setting, stays valid and means `not-published`.
- A consent setting that is present but malformed also means `not-published`, with a reason that tells it apart from no consent at all (B25).

#### B12 — A registered source opts in through its registration (P1)

**Given** a registered source, **when** a pull request gives it UsageConsent in `sources.json`, **then** the change is governed like any other change to `sources.json`: it merges only with current division steward approval. The source owner's confirmation is obtained before the pull request is opened, as for publishing the source's ontology.

#### B13 — A granted source's owner opts in without stewards (P1)

**Given** a granted source, **when** its owner gives UsageConsent in the source's own repository, **then** the next build publishes its usage without steward approval, as for the rest of the grant.

- The consent applies to every division the repository is granted to, unless the owner names the divisions it applies to (B26). The source owner documentation says so.
- Giving consent never makes the source invalid in a division running an older copy of the template. A division that does not know about UsageConsent ignores it (U5).

#### B14 — Withdrawing consent removes records from the next projection (P1)

**Given** a source whose usage is published, **when** its consent is withdrawn and the build runs, **then** the projection lists it as `not-published` with no records.

- The source owner documentation says that earlier projections stay in the division's git history, and that withdrawing consent does not remove them.

#### B25 — A consent problem is reported, never silent (P2)

**Given** a source whose consent setting is present but not one the build can read as a clear yes or no, such as `"publishUsage": "yes"` on a registered source or a granted consent file that is not valid, **when** the build runs, **then** the source is listed `not-published` with a reason that says its consent is invalid, and the build log names the source and what is wrong. The build still succeeds.

- A granted consent file that gives a clear yes or no, and also has fields this division does not know, still gives that answer. The build log names the unknown fields, so an owner can annotate the file or use a field from a later version without losing consent.
- Consent is never inferred: only an explicit yes publishes usage.

#### B26 — A granted source's owner can limit consent to named divisions (P2)

**Given** a granted source whose consent names one or more divisions by namespace, **when** a division's build runs, **then** the source's usage is published in the named divisions only. In any other division it is listed `not-published` as having no consent, and its graph is not read.

- Without a list, consent covers every division the repository is granted to, as before (B13).

#### B15 — The projection carries no definitions or file contents (P1)

**Given** any projection, **when** it is inspected, **then** it holds no concept definitions, no file contents and no line text. Node labels, paths, line numbers, blob ids, line counts, roles, kinds, IRIs and design statuses are the only source-derived values.

#### B24 — The projection is published only where the published catalog is (P1)

**Given** a division, public or private, **when** it publishes the projection, **then** the projection is committed only to the division repository, beside the published catalog, so exactly the readers of that repository can read it. This feature copies it to no site, workspace or other location.

### Outcome 4 — The converter can trust and replay what it reads

#### B17 — The same inputs give the same bytes (P1)

**Given** the same core, sources, links, source commits and committed published state, **when** the build runs twice, on any supported operating system, **then** the two projections are byte-identical. Sources, records, nodes and evidence entries appear in a documented, stable order that does not depend on file system or graph parse order.

#### B18 — The check fails when the published projection is stale (P1)

**Given** a division whose committed projection differs from what the build would write against the same clean source checkouts, **when** the division check runs, **then** it fails and names the projection, as it does for the other generated files.

#### B19 — The projection matches its documented format (P1)

**Given** the documented projection format, **when** the build writes a projection, **then** the projection has exactly the documented fields and states format version 1. The division check fails if the committed projection has a missing or undocumented field or another format version.

- A change that removes or renames a field, or changes what a value means, increases the format version, and the documentation records what changed. Adding a field is also a version change, because readers refuse unknown fields.

#### B20 — The projection names the catalog it belongs to (P1)

**Given** a projection, **when** a reader reads it, **then** it finds the division's namespace and the SHA-256 of the published catalog written by the same build. A reader that pins a division commit can check that the projection and the catalog at that commit belong together.

#### B21 — Scheduled sync publishes the projection with the catalog (P1)

**Given** a merged change to a source, its consent or the builder, **when** the scheduled or manually triggered sync runs, **then** its generated-only pull request includes the updated projection beside the other generated files. That pull request stays eligible for automatic merge when a trusted fresh build matches every generated file, the projection included, as GOVERNANCE.md describes for the catalog.

### Outcome 5 — Gaps stay visible

#### B16 — A source whose graph is missing or invalid is listed with its status (P1)

**Given** an opted-in source, **when** the build runs and its graph is not enabled, is absent at the pinned commit, or fails validation, **then** the projection lists the source with SourceUsageStatus `unavailable` (not enabled or absent) or `invalid` (fails validation), a reason, and no records.

- An unavailable or invalid graph never fails the build, so the catalog and the other sources' usage are still published.
- Evidence outside covered areas does not make a graph invalid for the projection (B7). This differs deliberately from an unreadable source ontology, which fails the build as today (U4).

#### B22 — A carried granted source is flagged stale (P1)

**Given** a granted source whose latest import failed or whose access was removed, so that the published catalog carries its last published version, **when** the build runs, **then** the projection lists the source with the carried commit, marked stale, and carries that source's records from the last committed projection unchanged. If the last committed projection had no records for it, it has none now.

- A stale source's records are never recomputed or extended, because the build cannot read its repository.

#### B23 — Statuses are distinguishable (P1)

**Given** sources in each state, **when** a reader reads the projection, **then** it can tell apart a source that has not given consent (`not-published`), a source with consent whose graph is unavailable or invalid, a source with consent and a readable graph that yields no records (`available`, no records), and a stale source. None of these is shown as an absence of the source.

## Quality attributes

| Id | Statement and measure | Serves |
| --- | --- | --- |
| Q1 | **Build cost.** On the existing 10,000-node, 50,000-assertion reference fixture as one opted-in source, writing the projection adds no more than 60 seconds to `npm run build` on a standard GitHub-hosted runner, measured as the difference between builds with and without that source's consent. | Outcome 4 |
| Q2 | **Determinism.** Two builds of the same inputs on Linux and on macOS or Windows produce byte-identical projections (B17). Verified by a test that builds twice and compares bytes, and by CI on Linux. | Outcome 4 |
| Q3 | **No leakage.** A test fixture whose source graph and files contain distinctive definition text and file contents produces a projection in which none of that text appears (B15). | Outcome 3 |
| Q4 | **Verifiable records.** For every record in the acceptance fixtures, opening each evidence path at the pinned commit gives the recorded blob id and line count, and the cited lines exist (B6). Checked on every record, not a sample. | Outcome 2 |
| Q5 | **No regression in published outputs.** For the same inputs, `dist/catalog.json`, `dist/catalog.md` and `dist/combined.nq` are byte-identical before and after this feature. | All |
| Q6 | **Readable documentation.** The projection format and the source owner documentation are plain Markdown that renders on GitHub, give every rule in text, and include one complete example projection. | Outcomes 3, 4 |

## Uncertainties

Every entry below is the analyst's call or a deferral, made from the vision and the issue 39 decisions under the autonomy Jamie chose; the user can overturn any of them in review.

| Id | Question | Decision or deferral |
| --- | --- | --- |
| U1 | Which assertions are usage? Every direct assertion, or only some? | **Analyst's call:** by default, an assertion whose subject or object is of a usage kind: system, component, dependency, deployment-resource or decision (B3). Code-level edges between files, symbols, tests, concepts and behaviours are left out by default, because they are rarely evidence of practice and would multiply the projection's size. **Amended 20 Dec (U17):** a division can choose its own kinds (B27). |
| U2 | Are decisions carried only through assertions, or also on their own? | **Analyst's call:** also on their own, as decision records, with every design status (B10, P2). An accepted ADR is the strongest evidence a catalog entry can have, and a decision node often has no assertion naming it. |
| U3 | What happens to evidence in areas the graph marks unknown or excluded? | **Analyst's call:** it is left out, and an assertion with no covered evidence is left out (B7). The source owner has said those areas are not reliably described. **Amended 20 Dec (U17):** this is a filter, never a reason to refuse the whole graph, even though the Ontology Kit's checker refuses such a graph. |
| U4 | Does an unavailable or invalid graph fail the build? | **Analyst's call:** no (B16). One source's graph should not stop the division publishing its catalog or other sources' usage. The status and reason make the gap visible. |
| U5 | Where does a granted source give consent, given that `.division-ontology.json` rejects unknown keys in divisions on older template copies? | **Analyst's call:** the behaviour only requires that consent never makes the source invalid in an older division (B13). Where it lives is **deferred to the architect**; the relationship master list's U21 chose a separate file for the same reason. |
| U6 | Does a granted source's consent name a division? | **Analyst's call:** by default no: it covers every division the repository is granted to, and the documentation says so (B13). **Amended 20 Dec (U17):** the owner may name the divisions it applies to (B26). |
| U7 | What does "stale" mean for a source? | **Analyst's call:** a granted source whose last published version is carried because its import failed or its access was removed (B22). A registered source is never stale: if it cannot be read, the build fails as today. A projection that lags its sources is caught by the check (B18), not by a flag. |
| U8 | Can a stale source's usage be refreshed? | **Analyst's call:** no. Its records are carried unchanged from the last committed projection, as the catalog carries its concepts (B22). |
| U9 | Are relationships resolved against the relationship master list? | **Analyst's call:** no. The relationship IRI is recorded as written (B4). Resolution belongs to consumers, as relationship-master-list U9 decided for the catalog. |
| U10 | How does the projection identify the division commit, which cannot appear in its own commit? | **Analyst's call:** the projection names the division namespace and the published catalog's SHA-256 (B20). The reader records the division commit it read, as issue 39 decision 6 already has the converter do. |
| U11 | Is the projection published anywhere other than the division repository? | **Analyst's call:** no (B24). Copying it to the site or workspace would widen its audience, which consent did not cover. |
| U12 | Does the projection need its own merge-policy treatment? | **Analyst's call:** it is a generated file like the catalog, so routine sync pull requests stay eligible for automatic merge when a trusted build matches it (B21). Consent changes in `sources.json` already need steward approval (B12). The mechanism is the architect's. |
| U13 | Which node details are carried? | **Analyst's call:** IRI, label, kind, the concept it denotes where present, and a decision's design status. Node IRIs and kinds keep later semantic matching possible, as Jamie asked. |
| U14 | Are file paths or labels themselves sensitive enough to withhold? | **Deferred, as out of scope.** Consent covers them. Withholding labels belongs with metadata-only sources (#425). |
| U15 | What are the exact field names, the file name, the record ordering and the documentation location? | **Deferred to the architect,** in the format ADR, which confluence-ontology-import#112 depends on. Constraints: B1, B5, B6, B17, B19 and B20. Issue 39 decision 2 names `dist/usage.json`. |
| U16 | Are the counts of left-out assertions worth the format cost? | **Analyst's call:** yes, as P2 (B9). They are cheap and stop "little evidence" being read as "little usage". |
| U17 | How strict should the feature be with its users? | **Jamie, 20 Dec:** the users are highly skilled, technical and trusted, and the tools should enable them with support rather than impose narrow restrictions; a hard block only where it is genuinely needed. Applied as: a hard block only for data integrity, consent or security; otherwise a default, an option or a warning. Kept as blocks: only an explicit yes gives consent (B11, B25); a source owner confirms before a registered source's consent is set (B12); every evidence entry's blob id and line range are verified (B6). Relaxed: B7, B25, B26, B27. |

## Terms

This feature adds these shared ontology terms to `core/ontology.ttl`. They are defined at the top of this page:

- **UsageProjection**;
- **UsageRecord**;
- **UsageConsent**;
- **SourceUsageStatus**: `available`, `unavailable`, `invalid` or `not-published`, with stale as a separate flag (B16, B22, B23).

It reuses the source knowledge graph's kinds, roles, bases, coverage statuses and design statuses from the Ontology Kit graph schema.
