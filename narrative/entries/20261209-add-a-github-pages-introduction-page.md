---
date: 2026-12-09
slug: add-a-github-pages-introduction-page
title: "Add a GitHub Pages introduction page"
summary: "Publish one hand-written static page from a dedicated `site/` folder through an Actions-based Pages deployment."
kind: product
status: accepted
sequence: 2026-12-09T18:42:57.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/385; merge commit aa2cf2c32dedc1365ce0bd34c908b482942f40b3"
---

## Context

The template had no public landing page. Its README is long and written for people already working in a checkout, so there was nowhere short to send someone deciding whether to use the template. Division copies inherit every workflow from the template, and a page about the template would be wrong if a copy published it.

## Decision

Publish one hand-written static page from a dedicated `site/` folder through an Actions-based Pages deployment. The deploy job is guarded by `github.repository == 'jamiemitchellconsultants/division-ontology'`, so copies carry the file but never publish it. Rejected alternatives: serving `docs/` through Jekyll, which would publish every feature artefact and ADR as unstyled pages; and having `init-division` delete the page and workflow, which would add template-only cleanup code for no benefit over the guard.

## Consequences

The page restates facts from the README and GOVERNANCE.md, so it can drift when they change; it links to those files for detail rather than duplicating it. Pages must be enabled by an administrator before anything is published. Whether division copies should get their own landing page is left open.

---

AI-Fingerprint: sha256:c77c0b5ebaef

🤖 Generated with [Claude Code](https://claude.com/claude-code)
