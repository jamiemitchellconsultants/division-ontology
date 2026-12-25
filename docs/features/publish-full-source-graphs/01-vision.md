---
feature: 478
slug: publish-full-source-graphs
phase: po
---

# Publish full source graphs

## Problem

A division creates its own repository from this template and fills it from source repositories it has access to. Skilled users work directly in that built repository. People without access to it use the deployed workspace. But the built repository collects only each source's vocabulary and, where it is switched on, a summary of usage. The knowledge itself stays behind in the sources: what each system is, what depends on what, what was decided, and the text that supports each claim. So a skilled user who wants that knowledge must clone every source. Whoever builds a workspace snapshot must have a checkout of every source too, and one missing checkout stops the build for all of them. When a source repository is archived, moved or deleted, its knowledge can no longer reach either audience in a new release. The built repository should hold everything the division has collected, and be enough on its own.

## Users

In priority order, which decides any conflict between them:

- **Division stewards**, who must keep what a source knew after the source has gone, and who build and deploy the workspace. The same team will often own the contributing repositories too.
- **Skilled technical users of the built repository, and the tools and agents they run.** They clone it and query it with their own tools. They need complete, standard data, not guidance.
- **Workspace users**, mostly analysts and architects, who have no access to the built repository. They keep the existing workspace, and gain knowledge that outlasts its source.

## Outcomes and measures

1. **The built repository holds everything a source's graph says.** Measure: for every fixture source with a graph, the collected graph has exactly the nodes, direct and inferred claims, evidence and coverage of the source's graph at the pinned commit, and the text of every cited line can be read in the built repository.
2. **Questions can be answered from a clone alone.** Measure: a fixed set of questions, some about one source and some joining several sources through shared terms and reviewed links, is answered correctly by standard RDF queries on a clone, with no network access and no source checkout.
3. **The workspace deploys from the built repository alone.** Measure: with no source checkout and no source credentials, a workspace snapshot is built and activated from the built repository. On the same fixture division, its search, exploration, cited text and impact results match those of a snapshot built from source checkouts today.
4. **Knowledge outlasts its source.** Measure: after a fixture source is retired and its repository deleted, the division's build and check pass, a new workspace snapshot can be built, and the questions in outcome 2 have the same answers, with the source shown as retired at its last commit.
5. **A graph problem stays contained and visible.** Measure: a source whose graph is absent or invalid still has its ontology imported, no other source is affected, and the catalog shows each source's graph status with the reason.

## Scope

- Importing each source's full knowledge graph the way its ontology is imported today, at the same pinned commit: nodes, direct and inferred claims, evidence locations and fingerprints, coverage, and the lines the claims cite. A source whose ontology is imported has its graph imported too, when it has one.
- Publishing it in the built repository as standard RDF with provenance, distinguishable from ontology statements, for steward-registered and granted sources.
- Retiring a source, so that one that has gone does not break the build or take its knowledge with it. A steward marks it as retired, and its last imported data stays, labelled as retired.
- Building the workspace snapshot from the built repository, with no access to any source.
- Each source's graph status, commit and coverage, shown beside today's import status.

## Out of scope

- A new viewer or explorer. The workspace already has one, and skilled users have their own tools.
- Access control, hosting or guided support for readers of the built repository. Access to the repository is the only control.
- Consent, withdrawal or other data ownership rules for graphs, beyond what registering or granting a source already involves.
- Size limits and storage for very large graphs. Source data is patchy. If there is ever enough to matter, that will justify changing how it is stored.
- Impact analysis outside the workspace.
- New links or equivalences. A source still owns its claims, and sources join only through shared terms and links a steward has reviewed.
- The rest of any source file, beyond the lines claims cite and the title and address of an exported page.
- Changes to the `dist/usage.json` format.
- Writing or correcting a source's graph.
- Changes to what workspace users can do or see, beyond retired sources being shown as retired.

## Research

- **The built repository has no graphs today.** [src/catalog.mjs](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/src/catalog.mjs) writes only the core and each source's ontology to `dist/combined.nq`. `dist/usage.json` adds direct claims that touch chosen kinds, decisions, and evidence locations without text.
- **The workspace build depends on every source.** [src/workspace/bundle.mjs](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/src/workspace/bundle.mjs) copies each graph and the whole of every file it cites from source checkouts. [src/c4/snapshot.mjs](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/src/c4/snapshot.mjs) verifies a checkout for every catalog source before building anything. The C4 command line uses the same loader.
- **Preservation is partial today.** A granted source that becomes unreadable is carried forward at its last published commit (ADR 0011). A registered source that cannot be read fails the build (ADR 0062), so removing it is the only way forward.
- **Real graphs are small so far.** Of the 16 repositories with an Ontology Kit configuration on the owner's machine, one has an enabled source graph: about 19 KiB of Turtle, citing 19 files that total 198 KiB. The three demo sources hold 58 to 67 claims each.
- **Keeping RDF in Git is established practice.** The Quit Store project versions RDF datasets in Git, and its [README](https://www.github.com/AKSW/QuitStore) describes sorted statements in a file named after each graph.
- **A fingerprint can still identify lost text.** The evidence records already hold Git blob ids. Software Heritage's [persistent identifiers](https://docs.softwareheritage.org/devel/swh-model/persistent-identifiers.html) use the same ids for file contents, with an optional line range, so evidence can be matched to any surviving copy.
- **Ontology import is the pattern to follow.** Registering or granting a source is enough to import its ontology. It is read at a pinned commit, validated and published by an automatic sync, and stewards approve only changes to shared meaning ([GOVERNANCE.md](https://github.com/jamiemitchellconsultants/division-ontology/blob/main/GOVERNANCE.md)).
- **An earlier decision this feature revisits.** ADR 0030 keeps page text inside the signed-in workspace.

## In the PO's own words

This section records what was said, not what was decided. The sections above it are the vision.

These are Jamie's words from 25 December 2026, in the order given. Each is shown with the question it answered, in brackets, where the words alone would not make sense. Where a reply picked an offered option, its text is the option's.

1. the full graph is still needed
2. [Who needs the full graph: preservation, tools and agents, division readers, or downstream builds?] a,b,c in that order
3. [What should be possible after a source has gone?] Claims only. I'll scope to claims, locations and fingerprints, with no cited text published. *(Replaced by 9.)*
4. [What should preservation cover?] Retire on purpose. Stewards can retire a source, keeping its last ontology and graph; removal still removes
5. [What must tools and agents be able to answer?] Across the division. Adds joins through shared terms and reviewed links; leaves impact to the workspace
6. [What should division readers see?] Interactive view. Adds a searchable or visual explorer, largely duplicating the workspace's *(Dropped after 7 and 8.)*
7. too much focus on repo access. This repo collects data from repo's into a repo , skilled technical users will access the repo holding the collected data  these technical users should not need active support nor be constrained by access control other that that of the repo itsself
8. one more point... This is a template repo so a user will create their own repo from the template, ingest data from repos they have access/permissions to, give access to the built repo as needed, and then deploy an application which has a UI (already built ) for  querying by people that dont have repo access
9. [Should the built repo collect the cited text and become the workspace's only source?] Collect cited text. Scope the vision so the workspace deploys from the built repo alone; no source access
10. [Merging, uncovered evidence, retirement, broken graphs and the fixed questions, settled with the analyst.] Merge automatically. Keep and mark it. Reversible by a steward. Show it as invalid. Approve all six
11. i am not worried about size limits , source data is very patchy, when there is enough source data to worry about there will be enough justification to change the persistence. do not emphasise data sovereignty  or life cycle. The person / team that is responsible for the built repo will probably be the same as owns the contributing repos. How far is the behaviour deviating from that already built for importing ontologies from source repos?
12. [Amend the vision: no separate agreement, withdrawal or size limits, and retirement kept small?] Yes
13. [Collect whole cited files, or only the cited lines?] brining in whole files seems too much
