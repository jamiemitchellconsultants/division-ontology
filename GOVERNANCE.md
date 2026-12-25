# Governance

## Shared terms

Division stewards are the GitHub logins listed in `division.json`; changing that list or the core namespace needs a current steward's approval. A division steward approves changes to `core/ontology.ttl`. A proposal identifies the concept's intended scope, canonical label, definition, source evidence, and consequences for existing links. The first approved concept is `StaffId`, the enterprise-wide staff number. A term can be added with one source when its definition is genuinely wider than that repository; a second repository is not invented to justify it.

A shared IRI is stable. Renaming a label does not silently change its meaning. A material change to meaning needs a new term or an explicit correction in the pull request. The `owl:versionInfo` value changes with a reviewed core release; consumers should pin the release when local checks are integrated.

## Sources and links

Every configured repository contributes all named concepts from its committed Turtle ontology. Source repositories own their definitions. This repository records their source commit in the generated catalog and keeps each source in its own RDF named graph.

A repository added to the division's read-only source App with a committed `.division-ontology.json` is a granted source. It joins without steward approval and contributes all its concepts, and its import status is published in the catalog. A granted source can never carry links or change shared terms, and a namespace that overlaps the core's or another source's is rejected, so the existing holder is unaffected. A repository that is also registered in `sources.json` is one source, and its steward registration governs.

A link is a reviewed assertion, never an automatic conclusion from a matching name. `exact` asserts class equivalence and therefore requires equal canonical labels; `specializes` asserts that the local class is narrower than the shared class. Incorrect links are corrected by a new pull request. Similarity suggestions may inform review but do not block or create links.

## Relationships

`relationships/master-list.json` is the division's relationship master list: the relationships that source graph claims may use, each with a definition and an impact direction. `docs/relationships.md` describes its format and how consumers read it. Division stewards review every change to `relationships/`, and a change merges only with current steward approval.

A supplier proposes a relationship by fork and pull request. The pull request is the proposal's status: open means pending; merged means accepted, and the entry is listed from the merge commit; closed without merging means rejected. A steward who will not accept a proposal closes it with the reason in a comment, rather than leaving it open.

Each entry has one meaning, stated as what kind of relationship it is and what distinguishes it, without using its name to define itself. Stewards decline a proposal that is the inverse of a current entry, such as `dependency-of` beside `depends-on`, or a synonym of one, and point to the existing entry; the supplier writes the claim with subject and object swapped instead.

Entries are retired, never deleted, and a retired entry's name and IRI are never reused. Only a definition's wording changes in place, and alternative IRIs may be added. A change of meaning or direction retires the entry and adds a new one. Everything in the list and its review is readable by everyone who can read this repository.

## Publication

Build and check against clean source checkouts. Authored changes to the core, source list, links or policy need a reviewed PR. A scheduled or manually triggered sync proposes `dist/` in a separate generated-only PR. It merges automatically only after a trusted fresh build matches every output file and existing linked concepts retain their meaning-bearing statements. Changes to linked concepts wait for current division steward approval. If a source fails to build, the last published catalog remains intact and the sync run fails for investigation.

The catalog records source commits so readers can judge freshness. The division publishes every concept and description of each registered or granted source, its knowledge graph and the lines that graph cites, to everyone who can read this repository, which is everyone when the repository is public. A private source may join only when its owner accepts that its ontology, knowledge graph and cited lines become readable by everyone who can read this repository. [Source graphs in the division repository](docs/source-graphs.md) says what is collected. New private sources need an administrator to expand the reader App installation; source registration never gives the agent repository access by itself.

## Retired sources

A steward retires a source by adding its id to the `retired` list in `sources.json`, and brings it back by removing the id. Both are changes to `sources.json`, so they merge only with current steward approval. The build never reads a retired source. It keeps the source's last published ontology, knowledge graph, cited lines, reviewed links and usage. [Source graphs in the division repository](docs/source-graphs.md#retiring-a-source) gives the steps.

## Usage

`dist/usage.json` is the division's UsageProjection: the systems, components, dependencies, deployment resources and decisions that each consenting source's knowledge graph says it uses, with the evidence lines behind each one. [The usage projection format](docs/usage-projection.md) describes it. It is a generated file, built, checked and proposed with the catalog, and never edited by hand.

Stewards choose which graph kinds count as usage. By default they are system, component, dependency, deployment resource and decision; `usageKinds` in `division.json` replaces that list for every source, as a steward-approved change. Evidence a source's graph places outside its covered areas is left out of the projection rather than making the graph invalid, and the build log counts it.

Usage is off by default. A registered source publishes its usage only when its `sources.json` entry has `"publishUsage": true`. `false`, or no key, means not published; any other value is listed as invalid consent, not published, and the build log names the source. That is a change to `sources.json`, so it merges only with current steward approval. Before the pull request is opened, the source owner confirms that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository.

A granted source's owner publishes its usage by committing `.division-usage.json`, containing `{ "schemaVersion": 1, "publishUsage": true }`, at the root of the repository's default branch. No steward approval is needed. The consent covers every division the repository is granted to, unless the file lists `divisions`: then only the divisions whose namespaces it names. Other keys, such as a note, are reported in the build log and do not change the answer. A file that does not give a clear yes or no is listed as invalid consent, and the build log says why. Setting `publishUsage` to `false`, or deleting the file, withdraws it from the next sync; earlier projections stay in each division's git history. A granted source that the catalog carries as stale keeps its last published usage, marked stale.
