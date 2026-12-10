---
date: 2026-12-10
slug: user-docs-acceptance-relationship-master-list
title: "[User] Docs & acceptance: relationship master list"
summary: "- Acceptance is automated end to end. At the owner's direction, every step with an expected result is a check that compares actual with expected results and reports only misses."
kind: product
status: accepted
sequence: 2026-12-10T17:53:44.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/414; merge commit 9cccb47e4c1ec6472dea843b9a38e5e3b117b4bb"
---

## Context

The relationship master list is built and merged (I1–I5). The user phase has to show, from the outside, that it does what the behaviours promised. That proof is needed both in a local build and in the deployed environment. For this feature the deployed environment is the public repository on GitHub: nothing new is deployed, and readers, suppliers and stewards all work through `main`, the contents API and pull request checks. This division registers no sources, so the published division has nothing for the impact engine to resolve.

## Decision

- Acceptance is automated end to end. At the owner's direction, every step with an expected result is a check that compares actual with expected results and reports only misses. The written walkthroughs are kept as the reference for investigating a miss.
- `test/acceptance/relationships.test.mjs` has one check per behaviour and per quality attribute. It drives the real `relationships check`, `init-division`, merge-policy decision and impact `paths` command (Node packager and .NET engine). It runs through `npm run acceptance:relationships`, not in CI's `npm test`, because it reads git history.
- `test/acceptance/relationships-deployed.mjs read` checks the published `main` read-only through the contents API and a clean clone. `propose` runs a real fork proposal from a second account, which a steward approves and then closes unmerged.
- B5, B6, B18, B20 and B25 have no deployed result and rest on the local executable run. The deployed division has no sources and no retired entries, and B25 creates a new division.

## Consequences

Anyone can rerun acceptance with one local command and one read-only deployed command. The fork-proposal run needs two GitHub accounts, so the owner runs it, and its results are added to `05-acceptance.md` before this pull request merges. Planted defects confirmed that the checks fail when they should, including the windowed impact trace that the command actually runs.
