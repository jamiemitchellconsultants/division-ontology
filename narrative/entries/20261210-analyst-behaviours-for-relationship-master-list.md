---
date: 2026-12-10
slug: analyst-behaviours-for-relationship-master-list
title: "[Analyst] Behaviours for Relationship master list"
summary: "A claim's relationship resolves to an entry by the entry's IRI, by a steward-reviewed alternative IRI (such as `kit:contains`), or by name under a namespace that the source itself declares in its division configuration."
kind: product
status: accepted
sequence: 2026-12-10T09:58:31.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/396; merge commit a7937419213940f97a864b3d7f41ff4604ae379c"
---

## Context

The accepted vision (#394) asks for a governed relationship list that any consumer reads at a commit, with steward-reviewed proposals by fork, retirement without deletion, a test list, and no dependency on a particular consumer. The research showed that the #198 impact engine matches relationships by full IRI, while suppliers using the kit's source graph can only write local names under their own namespace. Governance forbids treating a matching name as proof of the same meaning.

## Decision

A claim's relationship resolves to an entry by the entry's IRI, by a steward-reviewed alternative IRI (such as `kit:contains`), or by name under a namespace that the source itself declares in its division configuration. A granted source's owner makes that declaration alone. A matching name with no declaration stays unlisted. Only a definition's wording changes in place, and alternative IRIs can be added. A change of meaning or direction retires the entry and adds a new one, and retired entries keep resolving, with a `retired-relationship` gap. The starter set is `contains`, `communicates-with`, `depends-on`, `uses`, `implements`, `governs` and `owns`. Inverse pairs are not listed. A new division chooses at creation between the starter set and an empty list. The division does not enforce the list when it syncs the catalog, and `dist/catalog.json` is unchanged. Rejected: matching names in every source, entry-IRI-only matching, deleting unused entries, and changing a direction in place.

## Consequences

The architect chooses the list's location, file format and IRI pattern, keeps or supersedes ADR 0032, and decides whether list changes may share a pull request with other authored changes. Two questions are deliberately left open, untested, for live feedback: what a supplier does when no entry fits (U17), and what happens to a proposal no steward reviews (U20). The impact engine gains a resolution rule and a new gap code.

---

AI-Fingerprint: sha256:45c98bda78d2

🤖 Generated with [Claude Code](https://claude.com/claude-code)
