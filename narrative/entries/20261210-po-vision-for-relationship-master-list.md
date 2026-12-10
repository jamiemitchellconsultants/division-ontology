---
date: 2026-12-10
slug: po-vision-for-relationship-master-list
title: "[PO] Vision for Relationship master list"
summary: "The vision sets five outcomes: a list that consumers find, pin and read at a commit through a documented, versioned contract; complete entries (simple-identifier name, stable IRI, definition, and a required impact direction where \"none\"…"
kind: product
status: accepted
sequence: 2026-12-10T09:36:20.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/394; merge commit 408a377d7aa7112768c415b152d59c2cd97acdf2"
---

## Context

Source graph claims may use any relationship IRI today, so nobody can say what a relationship means or which way a change travels along it. The impact engine from #198 already reads a provisional list location (ADR 0032) and assumes subject-to-object with a gap until a list exists. confluence-ontology-import has deferred its Graph phase until the division publishes a governed list, and leaves the list's location and format to this repository. This repository is also a template that other divisions are created from.

## Decision

The vision sets five outcomes: a list that consumers find, pin and read at a commit through a documented, versioned contract; complete entries (simple-identifier name, stable IRI, definition, and a required impact direction where "none" is a reviewed value); proposals by fork and pull request decided by the existing division stewards; retirement without deletion or reuse, plus a separate published test list; and a template that depends on no particular consumer and stays free to change its own list. A reviewed starter set of real relationships ships with the feature. The list's location and format are left to the architect; `dist/catalog.json` publishing does not change. Rejected: a separate steward list, an optional impact direction, deleting retired entries, an issue-form proposal route, and any hard dependency on confluence-ontology-import or its skills.

## Consequences

The analyst must decide how a claim's relationship is tied to exactly one list entry without matching by name, since the impact engine matches by full IRI and suppliers use local names. The architect must keep ADR 0032's location and impact values or supersede it. Retirement details (reason, partial replacement), editorial versus semantic changes, inverse pairs and the starter set's contents remain open for later phases.

---

AI-Fingerprint: sha256:aedc5604f133

🤖 Generated with [Claude Code](https://claude.com/claude-code)
