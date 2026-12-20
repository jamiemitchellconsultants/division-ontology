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

A division covers a business area, so a division created from the template is expected to be private. Public stays available and is not prevented, but the behaviours and tests cover the private division only (U12).

### Outcome 1 — The founder chooses the division's visibility

- **B1 — Ask for visibility as a required choice (P1).** Given a founder asks an agent to create a division from the template, when the agent prompts for the required choices, then it asks for the division's visibility, public or private, without recommending either, and records the answer in the setup record. The visibility is never defaulted or invented: if the founder doesn't answer, the agent stops and asks, as it does for the other required choices.

- **B2 — Create the repository with the recorded visibility (P1).** Given the setup record holds private, when the agent creates the repository, then the new repository's GitHub visibility is private. The agent reads the visibility back from GitHub after creation and, if it differs, reports the mismatch and initialises nothing.

### Outcome 2 — The founder knows what private costs before choosing

- **B3 — State the private caveats before creation (P1).** Given the agent asks for the visibility, when it presents the private option, then, before anything is created, it states that:
  - branch protection and required checks on a private repository need a paid GitHub plan (Pro, Team or Enterprise Cloud), and without one the division's merge policy isn't enforced;
  - the division's published Pages site stays public unless the account can publish Pages privately.

- **B4 — Warn and continue when the plan is unconfirmed (P1).** Given a founder chooses private and doesn't confirm a plan that covers branch protection on private repositories, when the setup continues, then the agent creates the division, warns that the merge policy and required checks aren't enforced until the plan covers them, writes that warning into the setup record, and may report the setup complete.

- **B5 — Keep the Pages workflow and warn (P1).** Given a founder chooses private, when the setup completes, then the division keeps the Pages workflow, the setup record carries the warning that the Pages site stays public unless the account can publish Pages privately, and the agent neither turns the site off nor changes its visibility.

### Outcome 3 — Consent matches the readers

- **B6 — Ask the source owner to accept the division's readers (P1).** Given an agent is asked to add or join a private source to a division, when it reads the division repository's current visibility from GitHub and finds it private, then it asks the source owner to accept that every concept and description of the source becomes readable by everyone with read access to the division repository, and proceeds only with that acceptance. The source registration it proposes states the division's visibility, so the steward who approves it can see which readership the owner accepted.

- **B7 — Stop when the visibility can't be read (P2).** Given an agent onboarding a private source can't read the division repository's visibility from GitHub, when it would ask for consent, then it stops and reports the failure, and assumes neither visibility.

- **B8 — Publication wording is true in a private division (P1).** Given a private division, when a reader reads the publication statements in GOVERNANCE.md (Publication, and that the relationship list and its review are public), README.md and AGENTS.md (source onboarding), then each statement about who can read the catalog, the sources' content and the relationship list is true for a private repository, and none of them says the repository is public.

### Quality attributes

- **Q1 — Consent never understates the readers (outcome 3).** In every onboarding conversation and every publication statement, the stated readership is at least as wide as the division's real GitHub visibility at that moment. Measure: no walkthrough of B6 or B8 shows a statement naming a narrower readership than the repository's visibility returned by GitHub.
- **Q2 — No secrets in the setup record (all outcomes).** The visibility choice, the caveats and the warnings are recorded without any token, private key or password, as the setup guide already requires. Measure: the setup record of every walkthrough contains none.

### Uncertainties

| # | Question | Decision |
| --- | --- | --- |
| U1 | A founder picks private but can't confirm a plan covering branch protection. Stop, mark pending, or warn? | **Decided by the user:** warn and continue, and the setup may be reported complete (B4). |
| U2 | How does a later agent learn the division's visibility when onboarding? | **Decided by the user:** read it live from GitHub at onboarding time. Nothing is stored in `division.json`, so it can't go stale (B6). |
| U3 | What does a private division do with its Pages site? | **Settled by the vision:** keep the Pages workflow and warn that the site stays public unless the account can publish Pages privately. Turning it off or making it private for the founder is out of scope (B3, B5). |
| U4 | Should GitHub's `internal` visibility be offered? | **Deferred, out of scope:** only public and private are offered. Analyst's call. |
| U5 | Does `init-division` need to know the visibility, for example to write the matching publication wording? | **Analyst's call:** the behaviours fix the outcome only (B8). Whether the wording is neutral or written by `init-division` is passed to the architect. |
| U6 | Auto-merge in a private division whose required checks aren't enforced. | **Existing rule, unchanged:** the setup guide already sets `DIVISION_AUTO_MERGE_READY` only after the merge-policy gate is verified live. This feature adds no behaviour; checking the founder's plan is out of scope. |
| U7 | The agent can't read the division's visibility during onboarding. | **Analyst's call:** stop and report, assuming neither (B7). |
| U8 | Granted sources in a private division, where the owner grants access without a steward. | **Analyst's call:** allowed. The owner's grant is their acceptance, and B8's wording tells them who will read it. |
| U9 | Do the sync, the merge policy or the Apps depend on the division's visibility? | **Analyst's call, from code reading:** no. Nothing in `src/`, `scripts/` or `.github/workflows/` reads the repository's visibility, so the sync needs no behaviour of its own. |
| U10 | Changing an existing division's visibility. | **Deferred, out of scope** by the vision. B6 reads the live visibility, so onboarding stays correct if an administrator changes it anyway. |
| U11 | GOVERNANCE.md says a supplier proposes a relationship by fork and pull request, which only people with read access can do in a private division. | **Deferred, out of scope:** this is about who can propose, not publication. The wording stays as it is. |
| U12 | Which visibility do the behaviours and tests cover? | **Decided by the user (guidance):** a division covers a business area, so it is expected to be private. Private is not enforced, and a founder may still choose public, but a public division gets no behaviour or test of its own: its setup, its consent in onboarding and its publication wording are untested. |

### Terms

This feature introduces no domain term, so `core/ontology.ttl` is unchanged. The words below are vocabulary of the instructions, not ontology concepts:

- **Division visibility:** the GitHub visibility of a division repository, public or private, chosen at creation (B1, B2) and read live when onboarding (B6, B7).
- **Division readers:** everyone with read access to the division repository (B6, B8).

Existing terms used unchanged: setup record, declined default, pending hand-off, division steward, granted source.

## Architect: structure

**Basis:** the vision and behaviours above, the analyst handoff on #433, and the repository as it stands: `docs/agents-start-here.md`, the publication statements in GOVERNANCE.md, README.md and AGENTS.md, `scripts/init-division.mjs`, `.github/workflows/pages.yml` and `test/onboarding-docs.test.mjs`.

### Components

| Component | Responsibility | Serves |
| --- | --- | --- |
| **Setup guide** (`docs/agents-start-here.md`, changed) | Replaces the required public confirmation with a required visibility choice, public or private, offered without a recommendation and never defaulted. Before creation it states the private caveats: branch protection and required checks need a paid plan, and the division's published Pages site stays public unless the account can publish Pages privately. Creation passes the recorded visibility to `gh repo create` (`--private` or `--public`). Afterwards the agent reads it back with `gh repo view --json visibility`, and on a mismatch it reports and initialises nothing. In step 4, an unconfirmed plan produces a warning in the setup record, and the setup may still be reported complete. The setup record carries the visibility, the plan warning and the Pages warning, and no secrets. | B1–B5, Q2 |
| **Publication statements** (GOVERNANCE.md Publication and the relationship list's "is public" sentence, README.md's automation paragraph, AGENTS.md's onboarding rule, changed) | Worded once to hold for any visibility: readable by everyone who can read this repository, which is everyone when it is public. No statement says the repository is public. ADR 0058. | B8, Q1 |
| **Onboarding rule** (AGENTS.md, "Short agent requests" and the grant paragraph, changed) | Before asking for consent, the agent runs `gh repo view <division> --json visibility`. If the division is private, it asks the owner to accept that the source's concepts and descriptions become readable by everyone with read access to the division repository. If the command fails, it stops and reports. It states the visibility it read in the registration pull request's body, or in its report to the owner of a granted source. ADR 0059. | B6, B7, Q1 |
| **Pages workflow** (`.github/workflows/pages.yml`, unchanged) | Kept in every division as it is. It already publishes only from the template repository, so the feature edits nothing here, and the agent doesn't turn a site off or change its visibility. The warning about a division's Pages site lives in the setup guide and the setup record. | B5 |
| **Initialiser** (`scripts/init-division.mjs`, unchanged) | Takes no visibility argument. Its existing effects are unchanged, and the neutral wording it carries into each copy needs no rewriting (ADR 0058). | B8 |
| **Contract tests** (`test/onboarding-docs.test.mjs`, extended) | Pin the documents without creating a real repository. Setup guide: the visibility prompt with no recommendation, both caveats, the visibility passed to `gh repo create`, the read-back and stop on mismatch, the plan warning, the Pages warning and keep-the-workflow wording, and no secrets in the setup record. AGENTS.md: the `gh repo view --json visibility` step, consent to everyone with read access, the stop on failure, and the visibility stated in the registration. GOVERNANCE.md, README.md and AGENTS.md: none says the repository is public. The existing assertion that the guide mentions a "public repository" is replaced. Per U12, no test covers a public division. | B1–B8, Q1, Q2 |

### Structure

```mermaid
flowchart TD
  Founder["Founder: Create a division from this template"] --> Guide["docs/agents-start-here.md"]
  Guide --> Choice["Required choice: public or private, no recommendation"]
  Choice --> Caveats["Private caveats: paid plan, Pages site public"]
  Caveats --> Create["gh repo create --private"]
  Create --> ReadBack{"gh repo view: visibility matches?"}
  ReadBack -->|no| Stop["Report mismatch, initialise nothing"]
  ReadBack -->|yes| Init["init-division (unchanged)"]
  Init --> Plan{"Plan covers branch protection?"}
  Plan -->|unconfirmed| Warn["Warning in setup record, may report complete"]
  Plan -->|yes| Handover["Handover: setup record with visibility and Pages warning"]
  Warn --> Handover
  Owner["Later: add or join a private source"] --> Live{"gh repo view: visibility"}
  Live -->|private| Consent["Owner accepts the division's readers; visibility stated in the registration"]
  Live -->|error| Halt["Stop and report"]
```

All the changes are in documents an agent reads. No code, schema or workflow changes. The sync, the merge policy and the Apps don't read the repository's visibility (U9, confirmed again while designing), so they are untouched.

### Deployment and runtime

There is no runtime component and no deployment. The changed documents ship in the template and survive into every division copy. The tests run under the existing `npm test` (`node --test`) with no GitHub credentials, and they create no repository. No ontology, catalog, builder, merge-policy, workflow or workspace files change, and `dist/` is not regenerated.

### Traceability

| Id | Components |
| --- | --- |
| B1 | Setup guide, contract tests |
| B2 | Setup guide, contract tests |
| B3 | Setup guide, contract tests |
| B4 | Setup guide, contract tests |
| B5 | Setup guide, Pages workflow (unchanged), contract tests |
| B6 | Onboarding rule (ADR 0059), contract tests |
| B7 | Onboarding rule (ADR 0059), contract tests |
| B8 | Publication statements (ADR 0058), initialiser (unchanged), contract tests |
| Q1 | Publication statements, onboarding rule, contract tests |
| Q2 | Setup guide, contract tests |

### Decisions

- [ADR 0058 — Word publication statements for any division visibility](../../adr/0058-word-publication-statements-for-any-division-visibility.md)
- [ADR 0059 — Read the division's visibility live when onboarding a source](../../adr/0059-read-division-visibility-live-when-onboarding-a-source.md)

Architect's calls, open to steering: `pages.yml` is kept unchanged (B5); the visibility is stated in the registration pull request's body, not in `sources.json` (B6); the relationship proposal template's warning that a proposal is public is left as it is, because it names a wider readership than a private division has, which Q1 allows.
