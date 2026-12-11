---
date: 2026-12-11
slug: feat-cross-platform-node-js-workspace-publish-command-418
title: "feat: cross-platform Node.js workspace publish command (#418)"
summary: "Make a Node.js publish command the supported interface for local workspace publishing, with stage-only and activate steps, retry ownership, and an importable API."
kind: product
status: accepted
sequence: 2026-12-11T05:36:59.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/419; merge commit 83ab7595832f4c26dc2df3abb32cd62121fdd454"
---

## Context

Publishing to the local workspace went through `bootstrap.sh` and `demo.sh`, so it needed bash, could publish only sample data or a prebuilt bundle, always activated, and made every non-bash consumer copy the activation retry. architecture-governance-demo kept a Node.js port in step by hand.

## Decision

Make a Node.js publish command the supported interface for local workspace publishing, with stage-only and activate steps, retry ownership, and an importable API. Replace `demo.sh` with a Node.js script and reduce `bootstrap.sh` to a wrapper.

## Consequences

The local workspace and demo work without bash, including on Windows. Consumers can publish a real division and stage before switching without importing internal bundle modules, and architecture-governance-demo can drop its port (its #74). Callers that parsed `bootstrap.sh` stdout now get only the digest there.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:5af4126c1a0f
