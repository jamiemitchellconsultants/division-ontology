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

1. **The founder chooses the division's visibility.** Measure: an agent following the setup guide asks for public or private before creating anything, records the answer, and creates a repository whose GitHub visibility matches it. Public stays the recommended default.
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
