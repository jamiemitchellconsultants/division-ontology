---
feature: 433
slug: private-division-option
---

# Private division option

## Product owner: vision

### Problem

A founder creating a division from this template can only create a public one. The setup guide asks them to confirm that a public repository is intended and creates it with `--public`. GOVERNANCE.md, README.md and AGENTS.md say "This repository is public" as fact in every copy. So the owner of a private source repository can join only by making its whole ontology public, and many stay out, even where everyone who would read the division may see their content. The template itself never holds sources, so the gap is in what it hands to each division, not in what it publishes. [#432](https://github.com/jamiemitchellconsultants/division-ontology/issues/432)

### Users

- **Division founders**, and the agents acting for them, who create a division from the template and need to choose who can read it.
- **Private source owners**, who will let their ontology be read by the division's members but not by the public.
- **Stewards**, who approve source registrations and need to know who the catalog is published to when they ask a source owner for consent.

### Outcomes and measures

1. **The founder chooses the division's visibility.** Measure: an agent following the setup guide asks for public or private before creating anything, records the answer, and creates a repository whose GitHub visibility matches it.
2. **The founder knows what private costs before choosing.** Measure: the visibility prompt states that branch protection and required checks on a private repository need a paid GitHub plan, and that the division's published Pages site stays public unless the account can publish Pages privately.
3. **Consent matches the readers.** Measure: in a private division, the source-onboarding rules ask a private source's owner to accept publication to the division's readers, not to the public. In a public division they ask for the same public consent as today.

### Scope

- A required visibility choice, public or private, in the setup guide (`docs/agents-start-here.md`), replacing the public-only confirmation, with repository creation following the choice.
- The private caveats stated in that prompt: the plan needed for branch protection and required checks, and the Pages site's visibility.
- Publication wording in GOVERNANCE.md, README.md and AGENTS.md that is true in a public or a private division.
- The source owner's consent worded against the division's actual readers.
- Keeping the Pages workflow in a private division, with a warning only.

### Out of scope

- Changing the visibility of an existing division. Whatever a public division already published stays in its git history and any forks.
- Metadata-only sources, which stay deferred in [#425](https://github.com/jamiemitchellconsultants/division-ontology/issues/425).
- Per-source or per-reader access control inside a division, including in the runtime workspace.
- Turning the Pages site off, or making it private, on the founder's behalf.
- Checking or enforcing the founder's GitHub plan.

### Research

- **Branch protection and rulesets on private repositories need a paid plan.** GitHub Free covers protected branches and rulesets in public repositories only. GitHub Pro, Team and Enterprise Cloud cover private ones. The division's merge policy relies on required checks on `main`, so a private division on GitHub Free can't enforce it. [About protected branches](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches), [Converting branch protections to rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/converting-branch-protections-to-rulesets)
- **A private division's Pages site is public by default.** Pages on a private repository needs a paid plan. Restricting a Pages site to people with read access to the repository needs GitHub Enterprise Cloud, and even there sites are public by default unless the enterprise uses managed users. The template ships `.github/workflows/pages.yml`, so a private division would publish its catalog site publicly unless the founder acts. [About privately published GitHub Pages sites](https://docs.github.com/en/enterprise-cloud@latest/pages/getting-started-with-github-pages/about-privately-published-github-pages-sites), [Changing the visibility of your GitHub Pages site](https://docs.github.com/en/enterprise-cloud@latest/pages/getting-started-with-github-pages/changing-the-visibility-of-your-github-pages-site)
- **The sync already reads private sources through GitHub Apps.** The source-read and division-writer Apps don't depend on the division's visibility, so the sync needs no change for a private division. [docs/automation-setup.md](../../automation-setup.md)
- **The public assumption appears in four places.** These are the setup guide's required confirmation and `gh repo create --public`, GOVERNANCE.md Publication, README.md's automation paragraph, and AGENTS.md's onboarding rule. [docs/agents-start-here.md](../../agents-start-here.md), [GOVERNANCE.md](../../../GOVERNANCE.md)

## Analyst: behaviours

Behaviour references use the feature slug and a permanent id, for example private-division-option#B1. Published ids stay assigned to their original behaviours.

A division covers a business area, so a division created from the template is expected to be private. Public stays available and is not prevented, but the behaviours and tests cover the private division only (U12). Division founders, stewards and source owners are technically competent GitHub users, usually with admin permission on the division repository, so the behaviours state what they need to know and leave the rest to them (U13).

### Outcome 1 — The founder chooses the division's visibility

- **B1 — Ask for visibility as a required choice (P1).** Given a founder asks an agent to create a division from the template, when the agent prompts for the required choices, then it asks for the division's visibility, public or private, without recommending either, records the answer in the setup record, and creates the repository with that visibility. The visibility is never defaulted or invented: if the founder doesn't answer, the agent stops and asks, as it does for the other required choices.

### Outcome 2 — The founder knows what private costs before choosing

- **B3 — State the private caveats before creation (P1).** Given the agent asks for the visibility, when it presents the private option, then, before anything is created, it states briefly that:
  - branch protection and required checks on a private repository need a paid GitHub plan (Pro, Team or Enterprise Cloud), and without one the division's merge policy isn't enforced;
  - the division's published Pages site stays public unless the account can publish Pages privately.

### Outcome 3 — Consent matches the readers

- **B6 — Ask the source owner to accept the division's readers (P1).** Given an agent is asked to add or join a private source to a division, when it reads the division repository's current visibility from GitHub and finds it private, then it asks the source owner to accept that every concept and description of the source becomes readable by everyone with read access to the division repository, and proceeds only with that acceptance.

- **B8 — Publication wording is true in a private division (P1).** Given a private division, when a reader reads the publication statements in GOVERNANCE.md (Publication, and that the relationship list and its review are public), README.md and AGENTS.md (source onboarding), then each statement about who can read the catalog, the sources' content and the relationship list is true for a private repository, and none of them says the repository is public.

### Quality attributes

- **Q1 — Consent never understates the readers (outcome 3).** In every onboarding conversation and every publication statement, the stated readership is at least as wide as the division's real GitHub visibility at that moment. Measure: no walkthrough of B6 or B8 shows a statement naming a narrower readership than the repository's visibility returned by GitHub.

### Uncertainties

| # | Question | Decision |
| --- | --- | --- |
| U1 | A founder picks private but can't confirm a plan covering branch protection. Stop, mark pending, or warn? | **Decided by the user:** neither stop nor mark pending. B3's caveat is the warning; nothing further is recorded (U13). |
| U2 | How does a later agent learn the division's visibility when onboarding? | **Decided by the user:** read it live from GitHub at onboarding time. Nothing is stored in `division.json`, so it can't go stale (B6). |
| U3 | What does a private division do with its Pages site? | **Settled by the vision:** keep the Pages workflow and warn that the site stays public unless the account can publish Pages privately. Turning it off or making it private for the founder is out of scope. B3's caveat is the warning. |
| U4 | Should GitHub's `internal` visibility be offered? | **Deferred, out of scope:** only public and private are offered. Analyst's call. |
| U5 | Does `init-division` need to know the visibility, for example to write the matching publication wording? | **Analyst's call:** the behaviours fix the outcome only (B8). Whether the wording is neutral or written by `init-division` is passed to the architect. |
| U6 | Auto-merge in a private division whose required checks aren't enforced. | **Existing rule, unchanged:** the setup guide already sets `DIVISION_AUTO_MERGE_READY` only after the merge-policy gate is verified live. This feature adds no behaviour; checking the founder's plan is out of scope. |
| U7 | The agent can't read the division's visibility during onboarding. | **Decided by the user (U13):** no scripted behaviour. A failed `gh` call is visible to a competent user. |
| U8 | Granted sources in a private division, where the owner grants access without a steward. | **Analyst's call:** allowed. The owner's grant is their acceptance, and B8's wording tells them who will read it. |
| U9 | Do the sync, the merge policy or the Apps depend on the division's visibility? | **Analyst's call, from code reading:** no. Nothing in `src/`, `scripts/` or `.github/workflows/` reads the repository's visibility, so the sync needs no behaviour of its own. |
| U10 | Changing an existing division's visibility. | **Deferred, out of scope** by the vision. B6 reads the live visibility, so onboarding stays correct if an administrator changes it anyway. |
| U11 | GOVERNANCE.md says a supplier proposes a relationship by fork and pull request, which only people with read access can do in a private division. | **Deferred, out of scope:** this is about who can propose, not publication. The wording stays as it is. |
| U12 | Which visibility do the behaviours and tests cover? | **Decided by the user (guidance):** a division covers a business area, so it is expected to be private. Private is not enforced, and a founder may still choose public, but a public division gets no behaviour or test of its own: its setup, its consent in onboarding and its publication wording are untested. |
| U13 | How much guidance do the users need? | **Decided by the user (review steering on PR #434, guidance, not enforced):** founders, stewards and source owners are technically competent, know GitHub and generally have write, usually admin, permission on the division repository. The behaviours keep what they need to know (B1, B3, B6, B8) and retire the rest (B2, B4, B5, B7, Q2). |

### Terms

This feature introduces no domain term, so `core/ontology.ttl` is unchanged. The words below are vocabulary of the instructions, not ontology concepts:

- **Division visibility:** the GitHub visibility of a division repository, public or private, chosen at creation (B1) and read live when onboarding (B6).
- **Division readers:** everyone with read access to the division repository (B6, B8).

Existing terms used unchanged: setup record, declined default, pending hand-off, division steward, granted source.

### Retired behaviours

| Id | Was | Reason | Replaced by |
| --- | --- | --- | --- |
| B2 | Create the repository with the recorded visibility, read it back and stop on a mismatch. | U13: `gh repo create` succeeds or fails visibly to an admin. Creating with the recorded visibility moves into B1. | B1 |
| B4 | Warn, record the warning and continue when the plan is unconfirmed. | U13: B3's caveat is enough. | B3 |
| B5 | Keep the Pages workflow and record a Pages warning in the setup record. | U13: B3's caveat is the warning, and the workflow is kept with no action. | B3 |
| B7 | Stop and report when the division's visibility can't be read. | U13: a failed `gh` call is visible to a competent user. | none |
| Q2 | No secrets in the setup record. | U13: the setup guide already requires it, and this feature adds nothing to it. | none |

## Architect: structure

**Basis:** the vision and behaviours above, the analyst handoff on #433, the review steering on PR #434 (U13), and the repository as it stands: `docs/agents-start-here.md`, the publication statements in GOVERNANCE.md, README.md and AGENTS.md, `scripts/init-division.mjs`, `.github/workflows/pages.yml` and `test/onboarding-docs.test.mjs`.

### Components

| Component | Responsibility | Serves |
| --- | --- | --- |
| **Setup guide** (`docs/agents-start-here.md`, changed) | Replaces the required public confirmation with a required visibility choice, public or private, offered without a recommendation and never defaulted. Beside the choice, two short sentences state the private caveats: branch protection and required checks need a paid plan, without which the merge policy isn't enforced, and the division's published Pages site stays public unless the account can publish Pages privately. The creation step passes the recorded visibility to `gh repo create` (`--private` or `--public`). | B1, B3 |
| **Publication statements** (GOVERNANCE.md Publication and the relationship list's "is public" sentence, README.md's automation paragraph, AGENTS.md's onboarding rule, changed) | Worded once to hold for any visibility: readable by everyone who can read this repository, which is everyone when it is public. No statement says the repository is public. ADR 0058. | B8, Q1 |
| **Onboarding rule** (AGENTS.md, "Short agent requests" and the grant paragraph, changed) | Before asking for consent, the agent checks the division's visibility with `gh repo view <division> --json visibility`. If it is private, it asks the owner to accept that the source's concepts and descriptions become readable by everyone with read access to the division repository; if it is public, it asks for today's public consent, untested (U12). ADR 0059. | B6, Q1 |
| **Pages workflow** (`.github/workflows/pages.yml`, unchanged) | Kept in every division as it is, which is all the vision's "keep the Pages workflow" needs. It already publishes only from the template repository. | B3 |
| **Initialiser** (`scripts/init-division.mjs`, unchanged) | Takes no visibility argument. The neutral wording it carries into each copy needs no rewriting (ADR 0058). | B8 |
| **Contract tests** (`test/onboarding-docs.test.mjs`, extended) | Pin the documents without creating a real repository. Setup guide: the visibility as a required choice with no recommendation, the two caveats, and the visibility passed to `gh repo create`. AGENTS.md: the `gh repo view --json visibility` check and consent to everyone with read access. GOVERNANCE.md, README.md and AGENTS.md: none says the repository is public. The existing assertion that the guide mentions a "public repository" is replaced. Per U12, no test covers a public division. | B1, B3, B6, B8, Q1 |

### Structure

```mermaid
flowchart TD
  Founder["Founder: Create a division from this template"] --> Guide["docs/agents-start-here.md"]
  Guide --> Choice["Required choice: public or private, no recommendation, with the two private caveats"]
  Choice --> Create["gh repo create --private"]
  Create --> Init["init-division (unchanged)"]
  Owner["Later: add or join a private source"] --> Live["gh repo view: visibility"]
  Live -->|private| Consent["Owner accepts the division's readers"]
```

All the changes are in documents an agent reads. No code, schema or workflow changes. The sync, the merge policy and the Apps don't read the repository's visibility (U9), so they are untouched.

### Deployment and runtime

There is no runtime component and no deployment. The changed documents ship in the template and survive into every division copy. The tests run under the existing `npm test` (`node --test`) with no GitHub credentials, and they create no repository. No ontology, catalog, builder, merge-policy, workflow or workspace files change, and `dist/` is not regenerated.

### Traceability

| Id | Components |
| --- | --- |
| B1 | Setup guide, contract tests |
| B3 | Setup guide, Pages workflow (unchanged), contract tests |
| B6 | Onboarding rule (ADR 0059), contract tests |
| B8 | Publication statements (ADR 0058), initialiser (unchanged), contract tests |
| Q1 | Publication statements, onboarding rule, contract tests |

Retired ids B2, B4, B5, B7 and Q2 have no components.

### Decisions

- [ADR 0058 — Word publication statements for any division visibility](../../adr/0058-word-publication-statements-for-any-division-visibility.md)
- [ADR 0059 — Read the division's visibility live when onboarding a source](../../adr/0059-read-division-visibility-live-when-onboarding-a-source.md)

Architect's calls, open to steering: `pages.yml` is kept unchanged; the relationship proposal template's warning that a proposal is public is left as it is, because it names a wider readership than a private division has, which Q1 allows.

## User

### Runbook

#### Deploy

Nothing is installed or deployed. The feature ships as documents and tests in this template repository. Merging the build pull request (#438) puts the changed setup guide, GOVERNANCE.md, README.md and AGENTS.md on `main`, where any agent asked to create a division reads them, and every division created afterwards inherits them. **The deployed environment for acceptance is this repository on `main` after #438 merges.** A division created before the merge keeps the old public-only wording; its stewards can bring the four files' changes in through their own reviewed pull request.

1. Review and merge #438.
2. On `main`, run `node --test test/onboarding-docs.test.mjs` and `npm test`, and check that `grep -n -i "this repository is public" AGENTS.md GOVERNANCE.md README.md docs/agents-start-here.md` prints nothing.

#### Operate

- **Founder:** ask an agent to "Create a division from this template". Expect the visibility among the four required choices, offered as public or private with no recommendation, and the two private caveats before anything is created. Choose private for a business-area division. On GitHub Free a private division's merge policy isn't enforced; upgrade the plan if you need it enforced.
- **Agent onboarding a private source:** run `gh repo view <division owner/name> --json visibility` first. For `PRIVATE`, ask the source owner to accept that everyone with read access to the division repository will read the source's concepts and descriptions; for `PUBLIC`, ask for public consent.
- **Steward:** approve a source registration knowing that its readers are everyone who can read the division repository. Check the visibility in the repository settings or with the same `gh repo view` command.

Health check: `node --test test/onboarding-docs.test.mjs` passes, including the three cases named B1/B3, B8/Q1 and B6/B8/Q1, and `node scripts/feature.mjs check-frontmatter --feature 433` reports ok.

#### Recover

- **Wrong visibility at creation:** an admin changes it in the repository settings (Settings → General → Danger Zone → Change visibility). The publication wording holds for either visibility, and onboarding reads the visibility live, so nothing else changes. Anything a public repository already published stays in its git history and any forks.
- **The wording is wrong:** fix it through a reviewed pull request in the template. If the fix changes what a behaviour promises, run it through the feature workflow instead. Reverting #438 restores the public-only wording; divisions already created keep their copies, which their stewards own.
- **`npm test` hangs locally in `test/template.test.mjs`:** its `git ls-files` can hang when `core.fsmonitor` is on. Run `GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.fsmonitor GIT_CONFIG_VALUE_0=false npm test`. CI is unaffected.

### User guide

Written for the users named in the vision. Behaviour numbers match the analyst section.

- **Founder: choose the visibility (B1).** When an agent creates your division, it asks for the visibility alongside the target repository, namespace and stewards. It doesn't suggest either and won't proceed without an answer. A division covering a business area is normally private. The agent creates the repository with the visibility you give.
- **Founder: know what private costs (B3).** Before you choose, the agent tells you two things. Branch protection and required checks on a private repository need a paid GitHub plan (Pro, Team or Enterprise Cloud), and without one the division's merge policy isn't enforced. A Pages site published from a private division stays public unless your account can publish Pages privately.
- **Private source owner: what you're agreeing to (B6).** Before your repository joins a private division, the agent asks you to accept that every concept and description in your ontology will be readable by everyone with read access to the division repository, and joins nothing without that acceptance. Granting access yourself through the source-read App counts as that acceptance.
- **Steward and every reader: who can read the catalog (B8).** GOVERNANCE.md, README.md and AGENTS.md say that the catalog, the sources' content and the relationship list are readable by everyone who can read the repository. In a private division that means its members; none of these documents claims the repository is public.

### Acceptance

Walkthroughs come first: follow each one and record pass or fail for every step. Then approve and run the named executable test. Do this first in the local build (branch `feature/private-division-option/build`), then in the deployed environment (this repository on `main` after #438 merges). The executable acceptance tests are the contract tests in `test/onboarding-docs.test.mjs`, named after the behaviours they prove, plus the full `npm test`. Per U12, nothing covers a public division.

#### B1 — Visibility as a required choice

1. Open `docs/agents-start-here.md`, step 1, Required choices. Expected: a row "Division visibility: public or private".
2. Read the paragraph under the table. Expected: the visibility is named among the four that are never invented or defaulted, and public and private are offered without recommending either. No "public repository publishing source ontologies" confirmation remains.
3. Read step 2. Expected: `gh repo create … --template jamiemitchellconsultants/division-ontology --<recorded visibility> --clone`, followed by "Use `--private` or `--public`, as recorded."

Executable: "B1/B3: agents start here asks for public or private, recommends neither, and states the private caveats", plus the updated "agents start here asks for the required choices before creation".

#### B3 — Private caveats before creation

1. In step 1, find "Before the founder chooses, state the private caveats". Expected: it comes before step 2 (creation).
2. Expected first caveat: branch protection and required checks on a private repository need a paid GitHub plan (Pro, Team or Enterprise Cloud), and without one the merge policy isn't enforced.
3. Expected second caveat: the division's published Pages site stays public unless the account can publish Pages privately.

Executable: "B1/B3: …" (above).

#### B6 — Consent matches the division's readers

1. Open AGENTS.md, Short agent requests. Expected: before onboarding a private repository, the agent checks the visibility with `gh repo view <this repository's owner/name> --json visibility`.
2. Expected: for a private division, the owner confirms that its ontology may be read by everyone with read access to this repository, and the agent stops without that.
3. Run `gh repo view <a private division> --json visibility -q .visibility`. Expected: `PRIVATE`, which selects the private branch of step 2.

Executable: "B6/B8/Q1: AGENTS checks the division visibility and asks for matching consent".

#### B8 — Publication wording true in a private division

1. Read GOVERNANCE.md's relationship-list paragraph and Publication section, README.md's automation paragraph and AGENTS.md's onboarding paragraph. Expected: each says readable by everyone who can read this repository.
2. Run `grep -n -i "this repository is public" AGENTS.md GOVERNANCE.md README.md docs/agents-start-here.md`. Expected: no output.

Executable: "B8/Q1: GOVERNANCE and README word publication for any visibility" and "B6/B8/Q1: …".

#### Q1 — Consent never understates the readers (scripted inspection plus executable check)

1. Run `grep -n -i "is public\|becomes public\|may be public" AGENTS.md GOVERNANCE.md README.md docs/agents-start-here.md`. Expected: only the conditional clauses that apply when the repository is public ("which is everyone when the repository is public", "if it is public, … may be public"), each naming a readership at least as wide as the real one.
2. Expected: every statement of the readership is either "everyone who can read this repository" or "everyone with read access to this repository", both of which equal the real readership in any visibility.

Executable: the B8/Q1 and B6/B8/Q1 cases.

#### Results — local build

Local build: 20 December 2026, Claude Code session acting as user, branch `feature/private-division-option/build` at `e376b92` (the build commits merged with `main`).

| Id | Walkthrough | Executable | Notes |
| --- | --- | --- | --- |
| B1 | Pass, steps 1–3 | Pass | |
| B3 | Pass, steps 1–3 | Pass | |
| B6 | Pass, steps 1–2; step 3 deferred to the deployed layer | Pass | Step 3 needs a private division. Locally, `gh repo view` on the template returns `PUBLIC`, which selects the untested public branch. |
| B8 | Pass, steps 1–2 | Pass | The grep prints nothing. |
| Q1 | Scripted inspection pass: the only "public" hits are the two conditional clauses | Pass | |

Full suite: `npm test` with `core.fsmonitor` off, 523 pass, 0 fail. The earlier run with fsmonitor on hung in `test/template.test.mjs` (see Recover). CI on #438 passed at `1e39e95`. The feature owner approved the three executable tests (B1/B3, B8/Q1, B6/B8/Q1) on 20 December 2026.

#### Results — deployed environment

Deployed environment: 20 December 2026, Claude Code session acting as user, this repository on `main` at `a90368f`, the merge commit of build PR #438.

| Id | Walkthrough | Executable | Notes |
| --- | --- | --- | --- |
| B1 | Pass, steps 1–3 | Pass | |
| B3 | Pass, steps 1–3 | Pass | The caveats come before step 2. |
| B6 | Pass, steps 1–2; step 3 not run | Pass | Step 3 needs a real private division, and no throwaway repository was approved. The rule's private branch is checked by reading only. |
| B8 | Pass, steps 1–2 | Pass | The grep prints nothing. |
| Q1 | Scripted inspection pass: the only "public" hits are the two conditional clauses | Pass | |

Focused: `node --test test/onboarding-docs.test.mjs` passes 13 of 13. Full suite: `npm test` with `core.fsmonitor` off ran 523 tests with 522 passing. The one failure, `test/c4-cli.test.mjs` "invalid flags leave no output", was an `ENOTEMPTY` while removing its temporary fixture directory, unrelated to this feature; re-run alone, that file passes 13 of 13. CI on #438 passed (`test`, `test-node20`, `api-contract`, `feature-gate`, `merge-policy`, `relationships`). The frontmatter check is ok.
