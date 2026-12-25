---
date: 2026-12-25
slug: feat-publish-full-source-graphs-478
title: "feat: publish full source graphs (#478)"
summary: "- The four planned increments are delivered together, as the user asked: collection, snapshots from the clone, retirement, and documented questions."
kind: product
status: accepted
sequence: 2026-12-25T19:11:29.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/497; merge commit a6354b07243f6be75e20667595bdf3be84d3ed41"
---

## Context

The workspace could be published only by someone with a checkout of every source, one source with a bad citation stopped the whole snapshot, and a source's knowledge disappeared with its repository. The accepted architecture (ADRs 0065 to 0068) collects graphs while each source is open and builds everything else from this repository. An independent review of the finished build found that one relative address in one source's graph could make the shared file unreadable for every source.

## Decision

- The four planned increments are delivered together, as the user asked: collection, snapshots from the clone, retirement, and documented questions.
- A relative address in a graph resolves against the source's namespace, as the ontology import already does.
- A graph with an address or language tag that other RDF tools refuse, or with an RDF 1.2 triple term, is `invalid` on its own, so it cannot damage the shared file.
- The reason for an invalid graph names the file and the citation, because it is now published.
- Cited page text may appear in `dist/graphs.nq` and in no other published file. This narrows the impact assessment rule that it never reaches `dist/`.
- Usage withdrawn from a retired source returns only when the source is un-retired and read again.

## Consequences

- Whoever deploys the workspace needs only a clone of the division repository. `--checkout` is gone from the workspace commands.
- A division commit from before this feature cannot be made into a snapshot. Its next sync has to run first.
- Registering or granting a source now publishes its graph and cited lines as well as its ontology, and the governance and agent instructions say so.
- `oxigraph` is a new development dependency, used only by tests.
- A graph accepted before may now show as invalid if other RDF tools could not have read it.
