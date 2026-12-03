---
date: 2026-12-03
slug: let-phase-prs-link-and-retire-other-features-adrs
title: "Let phase PRs link and retire other features' ADRs"
summary: "ADRs stay owned by their feature, but another feature may retire one. It may change the status to superseded or deprecated and set `superseded-by` to an ADR that lists it in `supersedes`, and nothing else."
kind: product
status: accepted
sequence: 2026-12-03T06:31:23.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/324; merge commit 055931a5b614a469e0f68a56b072950a3f911673"
---

## Context

The feature gate made each ADR the property of the feature named in its frontmatter and rejected any edit to it from another feature's phase PR. The local `check-frontmatter` also treated every ADR linked from an artefact as touched. As a result, #277 could not mark ADRs 0022 and 0023 as superseded, and they still read as accepted. Visions had to cite earlier ADRs as plain text. #305 (saved graph arrangements) is about to need both: it will cite and probably supersede the explorer's ADRs.

## Decision

ADRs stay owned by their feature, but another feature may retire one. It may change the status to superseded or deprecated and set `superseded-by` to an ADR that lists it in `supersedes`, and nothing else. A new `supersedes` entry must come with that retirement in the same PR, so the two records cannot drift apart. The local check judges ADRs by what the branch changes, not by what artefacts link to. ADRs that predate the convention were given frontmatter outside any phase, so ownership is always known. Rejected: letting any phase PR edit any ADR, which loses ownership; using a `gate-override` for each supersession, which turns a routine step into an exception; and recording supersession only on the newer ADR, which leaves stale ADRs reading as accepted.

## Consequences

Architects supersede or deprecate earlier ADRs in the same phase PR as the replacement, and the gate checks both sides. A partly replaced ADR is marked superseded, so its replacement must restate what still stands. A repository that still has ADRs without frontmatter must backfill them in a separate PR before a feature can retire one. ADRs 0046 and 0047 still say that ADRs 0022 and 0023 were left unedited. That was true when they were written and is left as history.

---

AI-Fingerprint: sha256:5bf8e5563267

🤖 Generated with [Claude Code](https://claude.com/claude-code)
