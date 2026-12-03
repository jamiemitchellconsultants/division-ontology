---
date: 2026-12-03
slug: fix-stop-a-cached-graph-module-blanking-the-diagram-on-click
title: "fix: stop a cached graph module blanking the diagram on click"
summary: "The module URL names its content: a build-time hash of `graph-diagram.mjs` goes into the import path. Both Caddy configurations also send `no-cache` for static files, as production does."
kind: product
status: accepted
sequence: 2026-12-03T11:09:02.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/326; merge commit 3bc0c046ffb91d88a86b9c94fb136e002412f757"
---

## Context

The browser renderer and the Blazor component share a render protocol, and 287a82a changed it from full models to deltas. The assemblies are always fresh, but the module was an unversioned file, and the Caddy servers sent no `Cache-Control` for it. A browser that had cached the old module therefore ran it against the new assemblies, and the diagram went blank on the first click. Production already sent `no-cache` from S3. The demo and home-lab servers did not.

## Decision

The module URL names its content: a build-time hash of `graph-diagram.mjs` goes into the import path. Both Caddy configurations also send `no-cache` for static files, as production does. I rejected headers alone, because they can't evict copies browsers already hold. I also rejected .NET's import-map asset fingerprinting: the module is loaded through a relative dynamic import with a retry query, and the acceptance scripts import it from the page's `data-graph-module` path.

## Consequences

A change to `graph-diagram.mjs` changes its URL, so browsers fetch it again, and the vendored cytoscape import, which reuses the module's query, is refetched too. Every static file is now revalidated on each load in every environment. That costs a conditional request per file, but a browser can't mix releases. Other unversioned files (`graph-navigation-mark.js`, `workspace.css`) rely only on the revalidation header.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

---

AI-Fingerprint: sha256:e9434dd19c2a
