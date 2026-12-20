---
feature: 441
slug: usage-projection
phase: architect
sources: [01-vision.md, 02-behaviours.md]
---

# Publish a usage projection — architecture

**Feature:** [#441](https://github.com/jamiemitchellconsultants/division-ontology/issues/441) · **Phase:** [#444, Architect structure](https://github.com/jamiemitchellconsultants/division-ontology/issues/444)

This design serves the [behaviours](02-behaviours.md) and the [vision](01-vision.md). ADRs 0060 to 0064 record its decisions; ADR 0064 records the relaxations made when the behaviours were amended for trusted users (U17). ADR 0060 is the format contract that confluence-ontology-import#112 builds against.

The shape in one line: **one more generated file, written by the existing build from each source checkout while it is open, using the C4 graph loader, and governed exactly like the catalog.** Nothing new is deployed. Every piece runs where this repository already runs: a contributor's machine, GitHub Actions CI, the scheduled sync and the merge policy.

## Components

| Component | Responsibility | Behaviours |
| --- | --- | --- |
| **Usage consent reader** (new, in `src/usage.mjs`) | Decides UsageConsent for one source. Registered: `publishUsage === true` on its `sources.json` entry; another non-boolean value is `consent-invalid`. Granted: `.division-usage.json` at the imported commit, at most 16 KiB, `schemaVersion` 1 and a boolean `publishUsage`, an optional `divisions` list matched against this division's namespace, other keys reported (ADRs 0061, 0064). Returns consent, or `consent-absent` or `consent-invalid`, with warnings for the build log. Never throws for a source's content and never changes import status. | B11, B12, B13, B14, B25, B26 |
| **Source usage projector** (new, `projectSourceUsage` in `src/usage.mjs`) | For one open checkout and commit: reads `ontology.config.json`, calls `loadSourceGraph`, maps the loader's outcome to a SourceUsageStatus with a closed reason code, keeps direct assertions that touch one of the division's usage kinds and decision nodes, drops evidence outside covered areas and logs how many entries it dropped, gathers the nodes the records name, and counts left-out assertions. Content failures become status; git or file system failures throw (ADRs 0062, 0064). | B2, B3, B4, B6, B7, B8, B9, B10, B15, B16, B23, B27 |
| **C4 graph loader** (`src/c4/graph.mjs` and `src/c4/git.mjs`, changed) | Unchanged validation by default. Returns `graph.lineCounts`, per path, computed by the Ontology Kit definition from the bytes it already reads to check the blob. A new `allowUncoveredEvidence` option, used only by the projector, stops it refusing evidence outside covered areas while still verifying every entry. Git output is read with a 1 GiB buffer, or the size `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` sets (ADRs 0062, 0064). C4 and impact callers are unchanged. | B6, B7, B16, Q1, Q4 |
| **Division settings** (`src/division.mjs`, changed) | Accepts an optional `usageKinds` list in `division.json`, a non-empty list of distinct absolute kind IRIs, and refuses a malformed one. The build log notes a kind outside the Ontology Kit schema (ADR 0064). | B27 |
| **Stale carrier** (new, in `src/usage.mjs`) | Reads the committed `dist/usage.json` as a build input. For each granted source the catalog carries as stale, copies the previous entry unchanged when its commit matches, or lists the source `unavailable` with `source-not-readable` (ADR 0062). | B22, B23 |
| **Projection assembler and format** (new, `src/usage-format.mjs`) | Adds each source's identity fields, the division namespace and the SHA-256 of the rendered `catalog.json`, sorts and serialises the projection (ADR 0060), and validates it against the closed version 1 format. Exports the validator for tests and for the build's self-check. | B1, B5, B17, B19, B20, B23, Q2 |
| **Build command** (`src/cli.mjs`, `src/granted-sources.mjs`, `src/output.mjs`, changed) | Calls the projector inside each registered source's checkout scope and inside `importOne` for granted sources, passes outcomes to the assembler, and writes or checks `dist/usage.json` with the other generated files. | B1, B18, B24 |
| **Refresh and merge policy** (`src/verify-refresh.mjs`, `src/merge-policy.mjs`, `src/refresh-policy.mjs`, `src/refresh-body.mjs`, changed) | Treat `dist/usage.json` as generated: fresh-build byte match, no mixing with authored files, no effect on linked-concept drift, and new files detected for the sync pull request (ADR 0063). | B21 |
| **Documentation** (new `docs/usage-projection.md`; `GOVERNANCE.md`, `README.md`, `AGENTS.md` and `docs/agents-start-here.md`, changed) | The format with a complete example and its version history; how a registered or granted source opts in and out; that consent covers every division a granted repository is granted to unless its file names divisions; how stewards choose usage kinds; what the build log reports about consent and dropped evidence; that earlier projections stay in git history; and the agent step that gets the owner's confirmation before consent is set. | B12, B13, B14, B19, B25, B26, B27, Q6 |
| **Test fixtures** (`test/fixtures/c4/fixture-repos.mjs`, extended, and a new generated large source) | Source repositories with and without consent, valid, absent, disabled and invalid graphs, evidence outside covered areas, consent files with extra keys and division lists, a division with its own usage kinds, inferred and code-level assertions, decision nodes in each design status, a granted source carried stale, distinctive definition and file text for the leakage test, and a generated source graph repository of the reference size (10,000 nodes, 50,000 assertions; the existing reference fixture is a .NET impact bundle, not a source graph) for Q1. | All, Q1–Q5 |

## Structure

```mermaid
flowchart LR
  subgraph build[npm run build / check]
    S[sources.json] --> R[resolveSource: registered checkout]
    G[source-read App] --> I[importOne: granted checkout]
    R --> P[projectSourceUsage]
    I --> P
    P --> L[loadSourceGraph]
    C[consent reader] --> P
    D[committed dist/usage.json] --> T[stale carrier]
    P --> A[assembler + format validator]
    T --> A
    K[rendered catalog.json] -->|SHA-256| A
    A --> U[dist/usage.json]
  end
  U --> Sync[scheduled sync PR] --> M[merge policy: verifyRefresh]
  U -. read at a division commit .-> COI[confluence-ontology-import#112 converter]
```

1. The build resolves each registered source as today. While the checkout is open, it reads the source's ontology and then calls the projector with the registered consent.
2. For each granted source, `importOne` reads the configuration and ontology as today, then reads `.division-usage.json` and calls the projector before the checkout is cleaned up. The projector's entry travels in the import outcome.
3. `classifyGrantedSources` decides, as today, which granted sources are current and which are carried. Current ones use the fresh entry; carried ones go to the stale carrier.
4. After the catalog is rendered, the assembler hashes the `catalog.json` bytes, combines every entry, validates and serialises the projection, and `writeOutputs` or `checkOutputs` handles it with the other files.
5. The scheduled sync proposes `dist/` as today. The merge policy's `verifyRefresh` rebuilds from the base `dist/` and requires the projection to match.

Data lives only in git: consent in `sources.json` and source repositories, the projection in the division's `dist/`. There is no database, cache or service.

## Deployment and runtime

There is no `docs/architecture-baseline.md` and no catalog configuration, so the infrastructure scan ran from first principles. Nothing in the behaviours needs a new service, store, schedule, sign-in or outgoing message, so there were no deployment questions to ask.

| Need | What the behaviours imply | Answer |
| --- | --- | --- |
| Who signs in | Stewards and source owners use their own GitHub accounts; the sync uses its existing Apps. | No new sign-in or credential. |
| Stored files | One generated JSON file and an optional consent file in each granted source. | Git, in the repositories themselves. |
| Outgoing messages | None. | None. |
| Scheduled or background work | The projection must be refreshed with the catalog (B21). | The existing scheduled and manual sync. |
| External systems | Source repositories at their pinned commits; the converter reads the projection. | Existing clones; the GitHub contents API for readers. |
| Phones, offline, app stores | None. | Not applicable. |
| Who must reach it | Exactly the readers of the division repository (B24). | The division repository, public or private. |
| Load and response | At most 60 more seconds of build on the reference fixture (Q1). | In-process projection over the loaded graph; measured by a test on a generated source of the reference size. |
| Availability, retention, backups | The projection's history is git history; withdrawn consent does not erase it (B14). | GitHub hosts it; the documentation says so. |
| Security and privacy | No definitions, file contents or free-text errors (B15); consent before publication (B11–B13). | Closed reason codes (ADR 0060); consent reader (ADR 0061); leakage test (Q3). |

| Environment | Where and how it runs | Who can reach it |
| --- | --- | --- |
| Local | A steward or contributor runs `npm run build` or `npm run check` with `--checkout owner/name=/path` clean checkouts, on Node 20 or newer. | The person at the machine. |
| Pull request | GitHub Actions CI runs the tests and `npm run check`; the merge policy verifies generated pull requests. | Anyone who can open a pull request. |
| Scheduled sync | GitHub Actions, with the source-read App token for granted sources, as today. | Division maintainers through the sync pull request. |
| Published | `dist/usage.json` on the default branch, read at a commit. | Readers of the division repository. |

| Concern | Local | Pull request | Scheduled sync | Published |
| --- | --- | --- | --- | --- |
| Source access | `--checkout` clean checkouts, or clones of public sources | Clean checkouts in CI | Clones with the source-read App token | — |
| Consent | `sources.json`; `.division-usage.json` in checkouts | Same; `sources.json` changes steward-governed by the merge policy | Same | — |
| Graph reading | `loadSourceGraph` | `loadSourceGraph` | `loadSourceGraph` | — |
| Freshness | `npm run check` | `npm run check`; `verifyRefresh` for generated pull requests | `npm run build` | — |
| Reading | — | — | — | GitHub contents API or a clone at a commit, checked against `catalog.sha256` |

**Architect's calls**, each of which the user can overturn in review:

- **No new infrastructure.** Everything runs in the existing build, CI, sync and merge policy, so there is nothing new to operate or pay for.
- **One closed file with a per-source node table and graph IRIs (ADR 0060).** The converter needs nothing else, and semantic matching stays possible.
- **Granted consent in its own file, `.division-usage.json` (ADR 0061).** Older divisions are unaffected, following ADR 0056.
- **Project inside each checkout's existing scope (ADR 0062).** No source is cloned twice.
- **The C4 loader decides validity (ADR 0062).** The projection accepts exactly the graphs the kit and the C4 views accept.
- **Closed reason codes, no free text (ADR 0060).** No source text can reach the projection through an error message; the build log keeps the detail.
- **The projection is a generated catalog file (ADR 0063).** Routine syncs stay automatic, and consent is reviewed where it is given.
- **Tolerant loading is an option the projector turns on (ADR 0064).** C4 views and impact analysis keep refusing evidence outside covered areas; the projection filters it.
- **Consent problems and unused keys go to the build log, never to the projection (ADR 0064).** The format stays closed and free of source text.
- **A granted file's `divisions` list is matched exactly against the division's namespace (ADR 0064).** No normalisation, so a namespace typo shows in the build log rather than matching by accident.
- **Usage kinds live in `division.json` and are not recorded in the projection (ADR 0064).** A reader that needs them reads `division.json` at the same commit, so the format does not change.
- **Decision records do not depend on the usage kinds (ADR 0064).** An accepted ADR is always evidence (B10).
- **Git output buffer of 1 GiB, with an environment override (ADR 0064).** Large graphs read without a code change; output beyond it still fails the build clearly.

### Amended 20 December

The first version of this design reported a graph with evidence outside covered areas as `invalid`, because the Ontology Kit's checker and the C4 loader both refuse one, and raised that as a finding for the analyst. The behaviours were then amended for trusted users (U17): B7 and B16 now filter such evidence, and B25, B26 and B27 were added. ADR 0064 records how this design serves them and what it keeps as blocks. The format of `dist/usage.json` is unchanged.

## Traceability

| Id | Served by |
| --- | --- |
| B1 | Build command; assembler (empty `sources` for a division with none) |
| B2 | Source usage projector; C4 graph loader |
| B3 | Source usage projector (usage kinds filter, ADR 0060) |
| B4 | Source usage projector (relationship IRI copied as written) |
| B5 | Assembler (`id`, `origin`, `url`, `commit`) |
| B6 | C4 graph loader (blob and range verification, `lineCount`); projector |
| B7 | C4 graph loader (`allowUncoveredEvidence`, ADR 0064); projector's per-entry coverage check and build log count |
| B8 | Source usage projector (`basis` direct only, `leftOut.inferred`) |
| B9 | Source usage projector (`leftOut` counts) |
| B10 | Source usage projector (decision records) |
| B11 | Usage consent reader (`consent-absent` or `consent-invalid`); projector skips the graph without consent |
| B12 | Usage consent reader (`publishUsage` in `sources.json`); merge policy and code owners for `sources.json`; agent documentation |
| B13 | Usage consent reader (`.division-usage.json`); documentation |
| B14 | Usage consent reader (read every build); documentation of git history |
| B15 | Format (no definition, content or free-text fields); closed reason codes; leakage test |
| B16 | Source usage projector (`unavailable`, `invalid`, reason codes; build continues); C4 graph loader (uncovered evidence is not invalid for the projector) |
| B17 | Assembler (ordering and serialisation, ADR 0060) |
| B18 | Build command (`checkOutputs` includes `dist/usage.json`) |
| B19 | Format validator; `docs/usage-projection.md` version history |
| B20 | Assembler (`division.namespace`, `catalog.sha256`) |
| B21 | Refresh and merge policy (ADR 0063); scheduled sync |
| B22 | Stale carrier |
| B23 | Projector and stale carrier (distinct status, reason and `stale`) |
| B24 | Build command writes only `dist/`; no copy to Pages or workspace (ADR 0063) |
| B25 | Usage consent reader (`consent-invalid` for an unclear answer, warnings for unused keys); build log; documentation |
| B26 | Usage consent reader (`divisions` matched against `division.json`'s namespace; graph not read elsewhere); documentation |
| B27 | Division settings (`usageKinds`); source usage projector; merge policy and code owners for `division.json`; documentation |
| Q1 | Projector reusing one parse per source; git output buffer; timing test on the generated reference-size source |
| Q2 | Assembler ordering; double-build byte comparison test; CI |
| Q3 | Format and reason codes; leakage test fixture |
| Q4 | C4 graph loader verification; acceptance check of every record |
| Q5 | Catalog rendering untouched; byte-comparison test of the three existing outputs |
| Q6 | `docs/usage-projection.md` and source owner documentation |

## Decisions

- [ADR 0060 — Publish usage as a closed, versioned `dist/usage.json`](../../adr/0060-publish-usage-as-a-closed-versioned-dist-usage-json.md)
- [ADR 0061 — Record usage consent in `sources.json`, or in a granted source's own file](../../adr/0061-record-usage-consent-in-sources-json-or-a-granted-sources-own-file.md)
- [ADR 0062 — Project usage from each open checkout with the C4 graph loader](../../adr/0062-project-usage-from-each-open-checkout-with-the-c4-graph-loader.md)
- [ADR 0063 — Treat `dist/usage.json` as a generated catalog file](../../adr/0063-treat-dist-usage-json-as-a-generated-catalog-file.md)
- [ADR 0064 — Let trusted users relax the usage projection](../../adr/0064-let-trusted-users-relax-the-usage-projection.md)
