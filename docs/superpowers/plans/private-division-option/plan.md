# Private Division Option Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a founder create a private division from the template. The setup guide asks for public or private without recommending either and states the two private caveats. The publication statements become true for any visibility. Onboarding asks a private source's owner to accept the division's actual readers.

**Architecture:** Documentation and contract tests only, as the Architect section of the feature describes. Four files change: `docs/agents-start-here.md`, `GOVERNANCE.md`, `README.md` and `AGENTS.md`. `test/onboarding-docs.test.mjs` is extended. `scripts/init-division.mjs`, `.github/workflows/pages.yml`, `src/`, `core/`, `sources.json`, `links/`, `relationships/` and `dist/` are unchanged.

**Tech Stack:** Markdown; Node.js built-in test runner (`node --test`).

**Spec:** `docs/features/private-division-option/feature.md` (vision; behaviours B1, B3, B6, B8 and Q1; retired B2, B4, B5, B7 and Q2; uncertainties U1–U13; architecture), [ADR 0058](../../../adr/0058-word-publication-statements-for-any-division-visibility.md) and [ADR 0059](../../../adr/0059-read-division-visibility-live-when-onboarding-a-source.md).

## Global Constraints

- Retired ids B2, B4, B5, B7 and Q2 get no task or test.
- No test covers a public division (U12). The only public wording added is AGENTS.md's untested "if public, today's public consent" clause.
- The visibility choice carries no recommendation and is never defaulted (B1).
- The publication statements are worded once for any visibility: readable by everyone who can read this repository (ADR 0058). No statement in GOVERNANCE.md, README.md or AGENTS.md says the repository is public.
- Leave `docs/relationships.md` and `.github/pull_request_template.md` as they are: their "is public" warnings overstate the readership, which Q1 allows.
- No credentials in files or command arguments.
- Every task: write the test, run it and watch it fail, make the change, re-run the focused test, run `node scripts/feature.mjs check-frontmatter --feature 433`, inspect `git diff --cached`, commit with the task's message, and push.
- Focused test: `node --test test/onboarding-docs.test.mjs`. Full suite: `npm test`.

## Increments

This feature is one increment: four tasks, all documentation and tests, with no deployable boundary inside it.

| Increment | Behaviour ids | Quality attributes to respect | Tasks |
| --- | --- | --- | --- |
| 1 | B1, B3, B6, B8 | Q1 (Tasks 2 and 3 pin the readership wording) | Tasks 1–4 |

---

## Increment 1

### Task 1: Visibility choice and private caveats in the setup guide (B1, B3)

**Files:** `test/onboarding-docs.test.mjs` (modify the first agents-start-here test, append one test), `docs/agents-start-here.md` (modify).

- [ ] Replace `/public repository/i` in the existing "required choices" test with `/division visibility/i`, and append the B1/B3 test from the detailed plan.
- [ ] Run the focused test and watch it fail.
- [ ] In `docs/agents-start-here.md`: replace the public-confirmation row with the visibility row; name visibility in the "never invent… never default" sentence; add the private caveats paragraph; change `--public` in `gh repo create` to `--<recorded visibility>`, with `--private` or `--public` named.
- [ ] Re-run, check frontmatter, inspect, commit `Ask for the division's visibility in agents start here`, and push.

### Task 2: Publication statements in GOVERNANCE.md and README.md (B8, Q1)

**Files:** `test/onboarding-docs.test.mjs` (append), `GOVERNANCE.md` (modify lines 25 and 31), `README.md` (modify the automation paragraph).

- [ ] Append the B8 test for GOVERNANCE.md and README.md from the detailed plan. Run it and watch it fail.
- [ ] Rewrite the three statements as the detailed plan gives them.
- [ ] Re-run, check frontmatter, inspect, commit `Word GOVERNANCE and README publication for any visibility`, and push.

### Task 3: Onboarding consent in AGENTS.md (B6, B8, Q1)

**Files:** `test/onboarding-docs.test.mjs` (append), `AGENTS.md` (modify the "This repository is public." paragraph under Short agent requests).

- [ ] Append the B6/B8 test for AGENTS.md from the detailed plan. Run it and watch it fail.
- [ ] Replace the paragraph with the detailed plan's wording.
- [ ] Re-run, check frontmatter, inspect, commit `Match onboarding consent to the division's visibility`, and push.

### Task 4: Full verification

**Files:** none.

- [ ] Run `npm test`; every test passes.
- [ ] Run `grep -n -i "this repository is public" AGENTS.md GOVERNANCE.md README.md docs/agents-start-here.md` and expect no output.
- [ ] Run `node scripts/feature.mjs check-frontmatter --feature 433`.
- [ ] No commit; report the results in the increment handoff.
