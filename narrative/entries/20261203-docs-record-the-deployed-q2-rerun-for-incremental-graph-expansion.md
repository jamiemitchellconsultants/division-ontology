---
date: 2026-12-03
slug: docs-record-the-deployed-q2-rerun-for-incremental-graph-expansion
title: "docs: record the deployed Q2 rerun for incremental graph expansion"
summary: "- Clear the Q2 exception on the strength of the deployed rerun at the amended build. - Keep the 2 December failure in the record as history. - Leave the VoiceOver deferral as it stands."
kind: product
status: accepted
sequence: 2026-12-03T05:55:06.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/319; merge commit 92c09db6cf854228c3c573530089466cde3674dc"
---

## Context

User acceptance closed on 2 December with deployed Q2 failing at 702 ms. The responsiveness investigation went back to the build in #282. The build amendment in #317 removed per-change work that grew with the loaded graph.

## Decision

- Clear the Q2 exception on the strength of the deployed rerun at the amended build.
- Keep the 2 December failure in the record as history.
- Leave the VoiceOver deferral as it stands.

## Consequences

- Q2 now passes in both environments: 60 ms on the Mac and 106 ms on the home lab.
- The rerun had fewer gestures because expansion finished much faster. The long-frame record showed no frame of 100 ms or more during expansion.
- The manual VoiceOver walkthrough remains open.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:72c9f16ab2e3
