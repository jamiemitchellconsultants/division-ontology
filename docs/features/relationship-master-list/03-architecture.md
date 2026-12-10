---
feature: 387
slug: relationship-master-list
phase: architect
sources: [01-vision.md, 02-behaviours.md]
---

# Relationship master list — architecture

**Feature:** [#387](https://github.com/jamiemitchellconsultants/division-ontology/issues/387) · **Phase:** [#390, Architect structure](https://github.com/jamiemitchellconsultants/division-ontology/issues/390)

This design serves the [behaviours](02-behaviours.md) and the [vision](01-vision.md). ADRs 0053 to 0057 record its decisions, and ADR 0053 supersedes ADR 0032. B6 was edited in place during this phase, at the user's instruction (`02-behaviours.md`, U21): a granted source keeps its declaration in its own file, so older divisions are unaffected.

**Revised** on 10 December 2026 after a feature-analyze review (PR #398 comment). These changes are architectural only, and the behaviours are unchanged:
- `init-division` rewrites the list IRIs to the new namespace, and the initialisation commit is checked head-only (ADRs 0054 and 0055);
- registered declarations are validated by the relationships check, not by `loadSources`, so the catalog build never fails because of one (ADR 0056);
- changing a live division's namespace is unsupported, and B9 applies to every entry (ADR 0054).

The shape in one line: **authored JSON in `relationships/`, one dependency-free validator used everywhere, a trusted merge policy that judges forks, and resolution inside the existing .NET impact engine.** Nothing new is deployed. Every piece runs where this repository already runs: GitHub Actions, a contributor's machine, and the impact engine's existing hosts.

## Components

| Component | Responsibility | Behaviours |
| --- | --- | --- |
| **Relationship lists** (`relationships/master-list.json`, `relationships/test-list.json`) | The published RelationshipMasterList and TestRelationshipList: authored, steward-reviewed JSON in the format of ADR 0053. The real list ships with the seven starter entries. The test list holds `example-` entries covering every impact direction, an alternative IRI, and retired entries with and without a replacement. | B1, B12, B18, B21, B23 |
| **List validator** (new `src/relationships.mjs`, dependency-free) | Pure functions. It validates one list against the entry rules, the identifier rule, uniqueness, IRI and alternative-IRI rules, definitions, and collisions with core terms (ADR 0054). It compares a list with its base version (in-place limits, no deletion, no reuse, replacements). It checks that the test list does not overlap the real list, and validates RelationshipNameDeclarations. It returns every problem with its entry and reason, and never writes. | B6, B7, B8, B9, B10, B11, B19, B21, B23, Q1, Q3 |
| **Relationships command** (`src/cli.mjs relationships check [--base <ref>]`, also run by `npm run check`) | Reads both lists, `division.json`, `core/ontology.ttl` and `sources.json` at the working tree, then runs the validator on the lists and on registered declarations. With `--base`, which only the CI job on a pull request passes, it also reads the base versions through `git show` and applies the comparison rules. It exits non-zero and prints every problem. | B6, B7–B11, B19, B21, B23 |
| **CI relationships job** (new job in `.github/workflows/ci.yml`) | Runs the relationships command against the pull request's base commit on every `pull_request`, and head-only on a push to `main`, with `contents: read` and no secrets. It is early feedback only (ADR 0055). | B13, Q2 |
| **Merge policy** (`src/merge-policy.mjs`, `.github/workflows/merge-policy.yml`) | Adds both list paths to the steward-governed set. When a pull request changes either one, or `sources.json`, it fetches the head and base versions of the lists, `division.json` and `core/ontology.ttl` through the contents API as data. It runs the default branch's validator on them and lists every problem in the job summary. It then requires current approval from a steward in `division.json` with no outstanding change request. It runs on `pull_request_target`, so forks need no workflow approval. | B13, B15, B26, Q2 |
| **Code owners** (`.github/CODEOWNERS`) | Adds `/relationships/` to the stewards' lines, so the list has steward review before the automation setup. `init-division` already rewrites these lines for a new division. | B15, B26 |
| **Declaration readers** (`src/c4/snapshot.mjs`; `src/sources.mjs` `loadSources` unchanged) | `loadSources` ignores `relationshipNames` and never throws because of it, so the catalog build and the sync never fail because of a declaration. The snapshot takes a registered source's `relationshipNames` from `sources.json` at the catalog commit, and reads a granted source's `.division-relationships.json` from its verified checkout at its catalogued commit. It keeps only the declaration naming this division, and marks an invalid one for the engine's gap (ADR 0056). The catalog sync and `parseImportConfiguration` are untouched. | B4, B6 |
| **Impact packager** (`src/c4/master-list.mjs`, `src/c4/impact-input.mjs`, `src/workspace/bundle.mjs`) | Validates the real list with the list validator, so an invalid list fails packaging. Packages its bytes and identity as today, never the test list. Adds `relationshipNamespace`, or `relationshipDeclaration: "invalid"`, to each source in the impact input, only when it applies (ADR 0057). | B3, B5, B6, B22, Q4 |
| **Impact engine** (`runtime/RuntimeKnowledge.Impact`: `MasterList`, `Engine/Paths*`, `Render/AssessmentMarkdown`) | `MasterList.Resolve` applies the resolution rule: the entry's IRI, then an alternative IRI, then the declared namespace followed by an exact name. Paths follow resolved directions as `generalise-impact-assessment#B6` to `#B8` require. They follow retired entries and add a `retired-relationship` gap, and add `invalid-relationship-declaration` for each affected source. The shared renderer shows the new gaps on the command line and in the workspace alike. | B3, B5, B6, B20 |
| **Catalog builder** (`src/catalog.mjs`, unchanged) | Never reads `relationships/`. A regression test proves that `dist/catalog.json` is byte-identical with and without the lists and the declarations. | B4 |
| **Documentation** (new `docs/relationships.md`; `GOVERNANCE.md`; `README.md`; a "Relationship proposal" section in `.github/pull_request_template.md`) | `docs/relationships.md` is the consumer contract: locations, format and versions, IRI pattern, statuses, impact directions, the resolution rule, both declaration forms, the test list, and how to propose and follow a proposal. It is written for consumers in general. `GOVERNANCE.md` gives stewards the review rules: one meaning per entry, decline inverses and synonyms, close with a reason. The pull request template asks proposers why nothing fits, for an example claim in general terms and for any near-match, and warns that forks and pull requests are public. | B2, B14, B16, B17, B27, Q5, Q6 |
| **Template setup** (`scripts/init-division.mjs`, `docs/agents-start-here.md`) | `init-division` replaces the template namespace with the new one in both list files, as it already does in `core/ontology.ttl` (ADR 0054). It adds the optional setup "Start with an empty relationship list". If declined (the default), the starter set is kept. When accepted, `init-division --empty-relationship-list` writes a real list with no entries. The test list is kept either way. The founder commits the result directly as the initialisation commit, before branch protection, and the setup guide says not to open it as a pull request. It is checked head-only, so B25's "first commit" is this commit, and B11 and B19 apply from the next pull request on (ADR 0055). | B9, B25 |
| **Consumer-neutrality guard** (new test in `test/`) | Fails if any file under `src/`, `scripts/`, `runtime/`, `.github/` or `test/` names `confluence-ontology-import`, apart from the guard itself. No component reads, calls or vendors a consuming tool. | B24 |

## Structure

```mermaid
flowchart LR
    subgraph Repo["Division repository"]
        Lists[relationships/<br/>master-list.json<br/>test-list.json]
        Core[core/ontology.ttl<br/>division.json]
        Sources[sources.json<br/>relationshipNames]
        Docs[docs/relationships.md]
    end
    subgraph PR["A pull request, often from a fork"]
        CI[CI relationships job<br/>pull_request, read-only] --> Validator1[List validator<br/>from the PR]
        MP[Merge policy<br/>pull_request_target,<br/>default-branch code] -->|head and base<br/>as data| Validator2[List validator<br/>from main]
        MP --> Stewards{Current steward<br/>approval?}
    end
    Lists --> CI
    Lists --> MP
    Granted[Granted source repo<br/>.division-relationships.json] --> Packager
    Lists -->|real list only,<br/>at catalog commit| Packager[Impact packager<br/>Node]
    Sources --> Packager
    Packager -->|bundle: list bytes,<br/>per-source namespace| Engine[Impact engine<br/>.NET MasterList.Resolve]
    Engine --> Results[paths, gaps,<br/>assessments]
    Consumer[Any consuming tool] -->|contents API<br/>?ref=commit| Lists
    Consumer -.reads.-> Docs
```

- The list files are the only shared state. They are versioned by git, and every reader pins a commit (Q3).
- The catalog build and the sync do not read `relationships/` or `.division-relationships.json`. `dist/` is unchanged (B4).
- A list check judges a fork's pull request with the default branch's validator, so a pull request cannot loosen its own rules (ADR 0055).
- Consumers outside the repository use the documented contract and the GitHub contents API. Nothing here depends on them (B24, B27).

## Deployment and runtime

There is no `docs/architecture-baseline.md`, so the infrastructure scan ran from first principles. Nothing in the behaviours needs a new service, store, schedule, sign-in or outgoing message.

| Need | What the behaviours imply | Answer |
| --- | --- | --- |
| Who signs in | Suppliers and stewards use their own GitHub accounts. A supplier forks and opens a pull request, and a steward reviews it. | Existing GitHub accounts. No new sign-in. |
| Stored files | Two JSON files and an optional declaration file in source repositories. | Git, in the repositories themselves. |
| Outgoing messages | None. Reminders for unreviewed proposals are deliberately left open (U20). | None. |
| Scheduled or background work | None. The sync is unchanged (U9). | None. |
| External systems | The GitHub contents API, for consumers and for the merge policy reading a fork's head. | Already used by the merge policy. |
| Phones, offline, app stores | None. | Not applicable. |
| Who must reach it | Anyone, because the repository is public. | The public repository. |
| Load and response | Checks on 1,000 entries within 30 seconds (Q1). | In-memory JSON validation, measured by a test with a generated list. |
| Availability, retention, backups | The list's history is its git history, and nothing is deleted (B18). | GitHub hosts it. There is nothing else to back up. |
| Security and privacy | Fork checks run with no secrets (Q2). Everything is public (Q5). | ADR 0055. The documentation warns proposers. |

| Environment | Where and how it runs | Who can reach it |
| --- | --- | --- |
| Local | A contributor or steward runs `npm run check` or `node src/cli.mjs relationships check`. The impact command line runs as today. | The person at the machine. |
| Pull request | GitHub Actions: the CI relationships job (`pull_request`) and the merge policy (`pull_request_target`). | Anyone who can open a pull request, including from a fork. |
| Published | The default branch of the public repository, read through the GitHub contents API at a commit. | Anyone. |
| Impact runtime | The existing impact command line, snapshot publisher and workspace worker, which read the packaged list from the bundle. | As today. |

| Concern | Local | Pull request | Published | Impact runtime |
| --- | --- | --- | --- | --- |
| List storage | Working tree and `git show <base>` | Head and base commits, fetched through the contents API by the merge policy | Default branch at a commit | List bytes in the snapshot bundle |
| Validation | `src/relationships.mjs` from the working tree | The pull request's copy in CI; the default branch's copy in the merge policy | — | `src/relationships.mjs` while packaging |
| Steward approval | — | Merge policy, using `division.json`; CODEOWNERS before the automation setup | — | — |
| Declarations | `sources.json`; granted checkouts | The relationships check and the merge policy, for `sources.json` | `.division-relationships.json` in each granted source | Impact input `relationshipNamespace` |
| Consumer access | — | — | GitHub contents API, `?ref=<commit>` | — |

**Architect's calls**, each of which the user can overturn in review:

- **No new infrastructure.** Everything runs in the repository's existing CI, merge policy and impact hosts, so there is nothing new to operate or pay for.
- **The list is authored JSON beside the core, not in `dist/` (ADR 0053).** Consumers read a plain file, and the catalog cannot change by accident.
- **Two layers of checks (ADR 0055).** Forks get a trusted verdict without anyone approving a run, and contributors also get early feedback.
- **Base comparison only on pull requests (ADR 0055).** `npm run check` and pushes check the lists as they stand, so a division's initialisation commit, which rewrites IRIs, passes.
- **Registered declarations are checked at review, never at build (ADR 0056).** The catalog keeps publishing even if a bad declaration somehow reaches `main`. The engine then reports it as a gap.
- **A live namespace change is unsupported (ADR 0054).** A division that needs one changes the rules in its own repository.
- **Entry IRIs are the namespace plus the name (ADR 0054).** One obvious IRI per name, visible in review.
- **Resolution lives only in the .NET engine (ADR 0057).** Command-line and workspace results stay identical, and other consumers follow the documented rule.
- **Test entries are named `example-…`.** The test list can never collide with a real name.
- **A list change may share a pull request with other authored changes (U14).** The merge policy already requires steward approval for the whole pull request, and still refuses mixing with `dist/`.
- **"Start with an empty relationship list" is an optional setup, declined by default.** A new division gets the reviewed starter set unless its founder chooses otherwise.
- **Q1 is measured with a generated 1,000-entry list in the test suite.** CI enforces the 30 seconds.

## Traceability

| Id | Served by |
| --- | --- |
| B1 | Relationship lists; Documentation (location) |
| B2 | Documentation (format and versions); ADR 0053 |
| B3 | Impact packager; Impact engine; ADR 0053 (supersedes 0032) |
| B4 | Catalog builder (unchanged) and its regression test; Declaration readers (sync untouched) |
| B5 | Impact engine `MasterList.Resolve`; Impact packager (per-source namespace); ADR 0057 |
| B6 | Declaration readers; List validator and Relationships command (registered declaration rules); Merge policy (`sources.json`); Impact engine (`invalid-relationship-declaration`); ADR 0056 |
| B7 | List validator; Relationships command; Merge policy |
| B8 | List validator; Relationships command; Merge policy |
| B9 | List validator (with core terms, ADR 0054); Template setup (IRI rewrite at initialisation); Merge policy |
| B10 | List validator; Documentation (definition guidance) |
| B11 | List validator (base comparison); Merge policy (base version as data) |
| B12 | Relationship lists (starter entries); Merge policy (steward approval of the definitions) |
| B13 | Merge policy (`pull_request_target`, trusted); CI relationships job |
| B14 | Documentation (pull request template section, `docs/relationships.md`) |
| B15 | Merge policy; Code owners |
| B16 | Documentation (pull request state as status; steward guidance in `GOVERNANCE.md`) |
| B17 | Documentation (`GOVERNANCE.md` review guidance) |
| B18 | Relationship lists (retired fields); List validator; ADR 0053 |
| B19 | List validator (base comparison); Merge policy |
| B20 | Impact engine (retired facts and gap); ADR 0057 |
| B21 | Relationship lists (test list); List validator (overlap) |
| B22 | Impact packager (reads only `master-list.json`); ADR 0053 |
| B23 | List validator (same rules for the test list); Merge policy (governed path) |
| B24 | Consumer-neutrality guard |
| B25 | Template setup (IRI rewrite, `--empty-relationship-list`, optional setup, head-only check of the initialisation commit) |
| B26 | Merge policy (`division.json` stewards); Code owners (rewritten by `init-division`) |
| B27 | Documentation (`docs/relationships.md`) |
| Q1 | List validator; Q1 performance test |
| Q2 | Merge policy (default-branch code, candidate as data); CI relationships job (read-only, no secrets); ADR 0055 |
| Q3 | Relationship lists in git; List validator (never writes) |
| Q4 | Relationship lists in ADR 0053's format; a compatibility test with the pre-feature reader's rules |
| Q5 | Documentation (public warning) |
| Q6 | Documentation (plain Markdown, rules in text) |

## Decisions

- [ADR 0053 — Publish the relationship master list as versioned JSON in `relationships/`](../../adr/0053-publish-the-relationship-master-list-as-versioned-json-in-relationships.md) (supersedes [0032](../../adr/0032-pin-the-relationship-master-list-to-the-catalog-commit.md))
- [ADR 0054 — A new relationship's IRI is the division namespace followed by its name](../../adr/0054-name-relationship-iris-after-the-division-namespace-and-the-name.md)
- [ADR 0055 — Check list changes in CI for feedback, and in the trusted merge policy before merging](../../adr/0055-check-the-list-twice-untrusted-ci-for-feedback-trusted-merge-policy-to-merge.md)
- [ADR 0056 — Declare relationship names in `sources.json`, or in a granted source's own file](../../adr/0056-declare-relationship-names-in-sources-json-or-a-granted-sources-own-file.md)
- [ADR 0057 — Resolve claim relationships, and report retired ones, in the .NET impact engine](../../adr/0057-resolve-relationships-and-report-retired-ones-in-the-impact-engine.md)
