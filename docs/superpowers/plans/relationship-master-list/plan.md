# Relationship master list implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task by task. Steps use checkbox (`- [ ]`) syntax for tracking. Read the detailed companion file for the increment you are building, in `docs/detailed-implementations/relationship-master-list/`. It holds the complete tests and code fragments.

**Goal:** Publish the division's governed relationship master list, a test list and their checks. Give suppliers a fork-and-pull-request route under steward approval. Resolve source graph claims to list entries in the impact engine. Keep template divisions free of any consumer dependency.

**Architecture:** Authored JSON in `relationships/` (ADR 0053). One validator module, `src/relationships.mjs`, is used by:

- a new `relationships check` CLI command and the CI job, for feedback;
- the trusted merge policy, which judges fork pull requests on default-branch code (ADR 0055);
- impact packaging.

Declarations live in `sources.json` or in a granted source's own `.division-relationships.json` (ADR 0056). Resolution and the new gaps live only in the .NET impact engine, in both its in-memory and windowed traces (ADR 0057).

**Tech Stack:** Node.js 20+ with the existing `n3` dependency, the Node test runner and `yaml` for workflow tests; .NET (runtime/global.json) with xUnit. No new dependency, service or schedule.

**Spec:** `docs/features/relationship-master-list/01-vision.md`, `02-behaviours.md`, `03-architecture.md`; ADRs 0053–0057; the handoffs and the developer note on #387.

## Global constraints

- Never edit `dist/` by hand, and never stage it. The catalog builder (`src/catalog.mjs`) and the sync are not changed. `dist/catalog.json` must stay byte-identical for every input (B4).
- `parseImportConfiguration` and `.division-ontology.json` are not changed (U21, ADR 0056).
- Impact directions are exactly `subject-to-object`, `object-to-subject`, `both` and `none`. Statuses are exactly `current` and `retired`.
- Names match `/^[A-Za-z][A-Za-z0-9_-]{0,63}$/`. Name uniqueness ignores case. Resolution by name is exact and case-sensitive (B5, B8, B9).
- An entry's `iri` is the division namespace in `division.json` followed by its `name` (ADR 0054).
- Paths:
  - the real list: `relationships/master-list.json`;
  - the test list: `relationships/test-list.json`;
  - the granted declaration file: `.division-relationships.json`;
  - the declaration field: `relationshipNames: [{ "division", "namespace" }]`.
- Impact input keys are added only when they apply: `relationshipNamespace` or `relationshipDeclaration: "invalid"` on a source, after `evidenceSelectors` and before `graph`. Every existing corpus file and expected output stays byte-identical.
- New gap codes and reasons, copied exactly:
  - `invalid-relationship-declaration`: "The source's relationship name declaration is invalid, so its relationship names are not resolved".
  - `retired-relationship`: "This relationship is retired in the relationship master list; its impact direction is still followed".
- Packaging still fails with exactly `invalid relationship master list` for an unusable list.
- No file under `src/`, `scripts/`, `runtime/`, `.github/` or `test/` may contain the string `confluence-ontology-import` (B24).
- Each task is test first and ends in one focused commit and push, after a staged diff review (`git diff --cached`, `git diff --cached --check`). Run `npm test` after each Node task. After each .NET task, run `dotnet test runtime/RuntimeKnowledge.Tests` as well.

## Increments

A walking skeleton comes first: the validator, the command, the CI job and the lists. Every later increment builds on it. P1 behaviours come before P2. B17 and B23 are P2 but are delivered early, because they share a task with P1 work at no extra cost (see the reason column).

| Increment | Behaviour ids | Quality attributes to respect | Tasks | Detailed plan | Reason for order |
| --- | --- | --- | --- | --- | --- |
| I1. List contract and checks (walking skeleton) | B1, B2, B7, B8, B9, B10, B11, B12, B19, B21, B23 | Q1, Q3, Q4, Q6 | 1–5 | `i1-list-contract.md` | Everything else reads these files with this validator. B23 (P2) is the same comparison call applied to the test list. |
| I2. Steward review route | B13, B14, B15, B16, B17, B26 | Q2, Q5, Q6 | 6–7 | `i2-review-route.md` | Lets proposals arrive safely before consumers depend on resolution. B17 (P2) is one paragraph of the same `GOVERNANCE.md` section as B16. |
| I3. Resolution in the impact engine | B3, B4, B5, B6, B22 | Q3, Q4 | 8–12 | `i3-resolution.md` | Needs the I1 lists and validator. |
| I4. Template freedom and neutrality | B24, B25 | Q6 | 13–14 | `i4-template.md` | Needs the I1 lists to rewrite. |
| I5. Retired relationships and the consumer contract | B20, B27 | Q6 | 15–16 | `i5-retired-and-contract.md` | P2. Builds on I3's resolver and on every earlier documentation section. |

Every behaviour id B1–B27 appears exactly once above.

## File map and interfaces

| File | Responsibility |
| --- | --- |
| `src/relationships.mjs` (new) | Constants and pure rules: `parseList`, `validateList`, `compareLists`, `checkOverlap`, `validateDeclarations`, `parseDeclarationFile`, `declaredNamespace`, `validateForPackaging`, `checkRelationships`, `formatProblem`. |
| `src/cli.mjs` (modify) | `runRelationshipsCheck({root, base})`; `relationships check [--base <ref>]` dispatch; `check` also runs the head-only relationships check. |
| `relationships/master-list.json`, `relationships/test-list.json` (new) | The starter set and the test list. |
| `docs/relationships.md` (new) | The consumer contract (B2, B27). |
| `.github/workflows/ci.yml` (modify) | The `relationships` job. |
| `src/merge-policy.mjs`, `.github/workflows/merge-policy.yml` (modify) | Governed list paths, trusted relationship check, problems in the step summary. |
| `.github/CODEOWNERS`, `.github/pull_request_template.md`, `GOVERNANCE.md`, `README.md` (modify) | Review route and guidance. |
| `src/c4/snapshot.mjs`, `src/c4/impact-input.mjs`, `src/c4/master-list.mjs` (modify) | Declaration reading, impact input keys, packaging validation. |
| `runtime/RuntimeKnowledge.Impact/Model/MasterList.cs`, `ImpactModel.cs` (modify) | `RelationshipRule`, `Resolve`, namespaces, invalid sources. |
| `runtime/RuntimeKnowledge.Impact/Engine/Paths.cs`, `Paths.Windowed.cs` (modify) | Resolution, the invalid-declaration gap, and the retired gap (I5). |
| `runtime/RuntimeKnowledge.Impact/Model/OfflineImpactSnapshotReader.cs`, `runtime/RuntimeKnowledge.Store/ImpactProjectionWriter.cs` (modify) | `relationship` and `relationship-name` rows, and declaration fields on `source` rows. |
| `scripts/init-division.mjs`, `docs/agents-start-here.md` (modify) | IRI rewrite, `--empty-relationship-list`, the optional setup row and the direct-commit note. |

Shared shapes:

- `Problem = {file: string, entry: string, message: string}`, formatted as `` `${file}: ${entry}: ${message}` ``.
- `Entry = {name, iri, definition, impact, status, alternativeIris?: string[], replacedBy?: string, retirementReason?: string}`.
- `Declaration = {division: string, namespace: string}`.
- A snapshot source gains `relationshipNames: {namespace: string} | {invalid: true} | null`.
- .NET: `RelationshipRule(string Iri, string Name, string Impact, bool Retired, string? ReplacedBy)`.

## Review focus

1. **A fork that edits `src/relationships.mjs` to pass its own bad entry.** The merge policy must still fail, because it runs the default branch's validator on fetched data. Task 6 tests this with an injected reader, and never runs the candidate's code.
2. **A claim IRI that is both an entry's alternative IRI and a declared name** (parked as #399). The resolver must return exactly one rule, in ADR 0057's order (IRI, alternative, name), and both engines must agree. Tasks 10 and 11 pin the order.
3. **A `sources.json` with a malformed `relationshipNames`.** The catalog build and `npm run build` must still succeed and write identical bytes. Only the relationships check fails. Task 8 and Task 12 test this.
4. **A list file that is present but not valid JSON, or uses a `schemaVersion` other than 1.** The check reports one clear problem and does not crash. Packaging fails with exactly `invalid relationship master list`. Tasks 1 and 9 test this.
5. **`init-division` run on a template whose lists were already emptied, or run twice.** The rewrite must be idempotent and must not throw on an empty list. Task 13 tests this.

---

## I1. List contract and checks

### Task 1: List parsing and entry rules

**Files:** Create `src/relationships.mjs` (first part), `test/relationships-entries.test.mjs`.

**Interfaces:**
- Produces:
  - `RELATIONSHIP_LIST_PATH`, `TEST_LIST_PATH`, `DECLARATION_PATH`, `IMPACTS`, `STATUSES`;
  - `parseList(text, file) -> {list|null, problems: Problem[]}`;
  - `validateList(list, {file, namespace, coreIris: Set<string>}) -> Problem[]`;
  - `validateForPackaging(text) -> list` (throws `Error('invalid relationship master list')`);
  - `formatProblem(problem) -> string`.

Tests: one per rule in B7, B8, B9, B10 and the replacement part of B19. Also a Q4 test: every list that `validateList` accepts also passes the pre-feature reader rules (`schemaVersion` 1, a unique non-empty `iri`, a known `impact`).

Commit: `feat: validate relationship list entries`

### Task 2: Base comparison and test-list overlap

**Files:** Modify `src/relationships.mjs`; create `test/relationships-compare.test.mjs`.

**Interfaces:** Produces `compareLists(base, head, file) -> Problem[]` (B11, B18, B19) and `checkOverlap(real, test) -> Problem[]` (B21).

Commit: `feat: compare relationship lists with their base`

### Task 3: The relationships check command

**Files:** Modify `src/relationships.mjs` (`checkRelationships`) and `src/cli.mjs`; create `test/relationships-check.test.mjs`.

**Interfaces:**
- Consumes Tasks 1 and 2.
- Produces:
  - `checkRelationships({readHead, readBase?}) -> Problem[]`, where `readHead`/`readBase` are `(path) -> string|null`;
  - `runRelationshipsCheck({root, base?}) -> Problem[]`;
  - `runRelationshipsCli(argv, {root}) -> {problems}`.
- CLI: `node src/cli.mjs relationships check [--base <ref>]` exits 1 and prints each problem on stderr, or prints `relationships: ok`.
- `node src/cli.mjs check` also runs the head-only check, and throws when there are problems.

Tests include Q1: a generated 1,000-entry list plus a test list is checked in under 30,000 ms. Q3: the check never writes, so the working tree is unchanged.

Commit: `feat: add the relationships check command`

### Task 4: Starter set, test list and format documentation

**Files:** Create `relationships/master-list.json`, `relationships/test-list.json`, `docs/relationships.md` (sections: Location, Format and versions, Entries, IRIs); create `test/relationships-files.test.mjs`.

Tests:
- the repository's own lists pass `runRelationshipsCheck({root})` with no problems;
- the starter set equals B12's names, directions and alternative IRIs exactly, and every entry is `current`;
- the test list covers B21: one current entry for each direction, one with an alternative IRI, one retired with a replacement and one retired without;
- `docs/relationships.md` names both paths and all four directions (B1, B2).

The definitions are drafted for steward approval in the build pull request. `uses` and `depends-on` must state the line between them (the developer note on #387).

Commit: `feat: publish the starter relationship list and test list`

### Task 5: CI relationships job

**Files:** Modify `.github/workflows/ci.yml`; modify `test/workflow.test.mjs`.

The job runs on `pull_request` with `--base ${{ github.event.pull_request.base.sha }}`, and head-only on a push. It checks out with `fetch-depth: 0`, has no `secrets.` reference, and the workflow keeps `permissions: contents: read` (Q2).

Commit: `ci: check relationship lists on pull requests`

**I1 boundary:** stop, check that CI is green, and post the increment handoff.

---

## I2. Steward review route

### Task 6: Merge policy judges relationship changes

**Files:** Modify `src/merge-policy.mjs` and `.github/workflows/merge-policy.yml` (no new secret, and `pull-requests: read` stays); modify `test/merge-policy.test.mjs`.

**Interfaces:**
- Consumes `checkRelationships`.
- Produces:
  - `RELATIONSHIP_GOVERNED` (a Set of the two list paths);
  - `needsRelationshipCheck(changedPaths) -> boolean` (true for either list or `sources.json`);
  - `relationshipProblemsFor({changedPaths, readHead, readBase}) -> Problem[]`;
  - `evaluateMergePolicy({..., relationshipProblems = []})`, which returns `{allowed:false, reason:'relationship list check failed with N problem(s)'}` whenever problems exist, whatever the reviews say.
- `checkPr` prefetches each needed path at the head (head repository) and at the base, through the contents API with `Accept: application/vnd.github.raw+json`. A 404 means null. Problems are appended to `$GITHUB_STEP_SUMMARY`.

Tests:
- the two list paths need current steward approval, and a steward's change request blocks them (B15, B26);
- problems block even an approved head;
- an injected reader whose head has a bad entry yields problems (Review focus 1);
- a pull request touching only `README.md` needs no relationship check.

Commit: `feat: steward-govern relationship list changes in the merge policy`

### Task 7: Code owners, proposal template and steward guidance

**Files:**
- Modify `.github/CODEOWNERS` (add `/relationships/ @jamiemitchellconsultants @james-mitchell-ba`), `.github/pull_request_template.md` (a "Relationship proposal" section), `GOVERNANCE.md` (a "Relationships" section) and `docs/relationships.md` (a "Proposing a relationship" section).
- Create `test/relationships-review-docs.test.mjs`.

Tests:
- CODEOWNERS has a `/relationships/` line owned by exactly the `division.json` stewards;
- the template asks for why no entry fits, an example claim in general terms and any near-match considered, and warns that forks and pull requests are public (B14, Q5);
- `GOVERNANCE.md` states merged means accepted, closed without merging means rejected, open means pending, close-with-reason, and declining inverses and synonyms (B16, B17).

Commit: `docs: describe the relationship proposal and review route`

**I2 boundary:** stop and post the increment handoff.

---

## I3. Resolution in the impact engine

### Task 8: Declaration rules and registered declarations

**Files:** Modify `src/relationships.mjs` and `test/relationships-check.test.mjs`; create `test/relationships-declarations.test.mjs`.

**Interfaces:**
- Produces:
  - `validateDeclarations(value, {file, coreNamespace, otherNamespaces}) -> {declarations: Declaration[], problems}`, where `declarations` is empty whenever there are problems;
  - `parseDeclarationFile(text, options) -> same`;
  - `declaredNamespace(declarations, divisionNamespace) -> string|null`.
- `checkRelationships` validates each `sources.json` entry's `relationshipNames`. `otherNamespaces` is the namespaces of the other `sources.json` entries and of the other `dist/catalog.json` sources.
- `loadSources` is not changed, and must keep ignoring the field (Review focus 3).

Commit: `feat: validate relationship name declarations`

### Task 9: Snapshot declarations, impact input and packaging validation

**Files:** Modify `src/c4/snapshot.mjs`, `src/c4/impact-input.mjs` and `src/c4/master-list.mjs`; modify `test/impact-master-list.test.mjs`; create `test/impact-relationship-names.test.mjs`.

**Interfaces:**
- Snapshot sources gain `relationshipNames`. The division namespace comes from `division.json` at the catalog commit (null if absent, which means no declarations). The rules:
  - a registered source's declaration comes from its `sources.json` entry;
  - a granted source's declaration comes from `.division-relationships.json` read with `readAtCommit(checkout, commit, …)`;
  - other namespaces come from `catalog.sources[].namespace`.
- `buildImpactInput` adds `relationshipNamespace` or `relationshipDeclaration: 'invalid'` per source.
- `loadMasterList` validates with `validateForPackaging`.
- The packager never reads `relationships/test-list.json` (B22).

Commit: `feat: package relationship name declarations for the impact engine`

### Task 10: .NET resolver and the in-memory trace

**Files:** Modify `runtime/RuntimeKnowledge.Impact/Model/MasterList.cs`, `Model/ImpactModel.cs` (`SourceModel.RelationshipNamespace`, `SourceModel.RelationshipDeclaration`) and `Engine/Paths.cs`; create `runtime/RuntimeKnowledge.Tests/Impact/ResolutionTests.cs`.

**Interfaces:**
- `RelationshipRule` with `ToJson()` and `FromJson(JsonObject)`.
- `MasterList.Resolve(string sourceId, string relationshipIri) -> RelationshipRule?`, in the order IRI, then alternative IRI, then declared namespace followed by an exact name.
- `MasterList.Rules` (key → rule, covering entry and alternative IRIs), `MasterList.Names` (name → entry IRI), and `MasterList.InvalidDeclarationSources` (ordinal-sorted).
- `Paths.ModelGaps` yields one `invalid-relationship-declaration` gap for each invalid source when a list exists.

Commit: `feat: resolve claim relationships through the master list`

### Task 11: Windowed trace and projection rows

**Files:** Modify `runtime/RuntimeKnowledge.Impact/Model/OfflineImpactSnapshotReader.cs`, `runtime/RuntimeKnowledge.Store/ImpactProjectionWriter.cs` and `runtime/RuntimeKnowledge.Impact/Engine/Paths.Windowed.cs`; modify `runtime/RuntimeKnowledge.Tests/Impact/WindowedTraceTests.cs`.

**Interfaces:**
- New rows:
  - `relationship` (ItemKey = entry or alternative IRI; body = `RelationshipRule.ToJson()`);
  - `relationship-name` (ItemKey = name; body = entry IRI).
- `source` rows carry `relationshipNamespace` or `relationshipDeclaration` when present.
- Windowed `ResolveAsync(sourceId, relationship)` looks up:
  1. the `relationship` row;
  2. then the legacy `direction` row (rule with `Retired:false`, `Name:""`);
  3. then the declared namespace followed by a `relationship-name` row.

  Its cache key includes the source id.
- Parity: `Paths.Read` and `Paths.TraceAsync` give identical files for the resolution fixtures.

Commit: `feat: resolve relationships in the windowed impact trace`

### Task 12: Catalog-unchanged regression and resolution documentation

**Files:** Create `test/relationships-catalog-unchanged.test.mjs`; modify `docs/relationships.md` (sections: Resolution, Declaring relationship names).

Test: a fixture division builds byte-identical `dist/` files in three cases: without `relationships/`; with both lists; and with a registered source carrying a malformed `relationshipNames` (B4, Review focus 3).

Commit: `test: prove the catalog ignores relationship lists and declarations`

**I3 boundary:** stop, check CI, and post the increment handoff.

---

## I4. Template freedom and neutrality

### Task 13: Initialisation rewrites and the empty-list setup

**Files:** Modify `scripts/init-division.mjs`, `docs/agents-start-here.md` and `test/init-division.test.mjs`.

**Interfaces:**
- `initDivision(argv)` accepts `--empty-relationship-list` (a flag with no value). It replaces the old namespace with the new one in both list files, when they exist, and writes `{"schemaVersion":1,"relationships":[]}` to the real list when the flag is given.
- The setup guide gains the optional setup row and its declined default, the flag in step 3, and the line "Commit the initialisation directly; do not open it as a pull request."

Tests:
- after initialisation, `runRelationshipsCheck({root})` finds no problems, both with and without the flag (B25);
- every entry IRI starts with the new namespace;
- the test list is kept;
- running it twice is idempotent (Review focus 5).

Commit: `feat: initialise relationship lists for a new division`

### Task 14: Consumer-neutrality guard

**Files:** Create `test/consumer-neutrality.test.mjs`.

The test walks `src/`, `scripts/`, `runtime/` (skipping `bin/`, `obj/` and `node_modules/`), `.github/` and `test/`. It fails on any file containing the joined string `['confluence', 'ontology', 'import'].join('-')` (B24).

Commit: `test: guard against consumer-specific code`

**I4 boundary:** stop and post the increment handoff.

---

## I5. Retired relationships and the consumer contract

### Task 15: The retired-relationship gap

**Files:** Modify `runtime/RuntimeKnowledge.Impact/Engine/Paths.cs` and `Paths.Windowed.cs`; modify `runtime/RuntimeKnowledge.Tests/Impact/ResolutionTests.cs` and `WindowedTraceTests.cs`.

A retired rule is still followed in its direction. Each retired entry met adds one gap: `{code:"retired-relationship", relationship:<entry IRI>, replacedBy?:<name>, nodes, assertions, reason}`. These gaps go after the unlisted gaps and before the term gaps, ordered by IRI. Both engines must agree (B20).

Commit: `feat: report retired relationships in impact traces`

### Task 16: Consumer contract complete

**Files:** Modify `docs/relationships.md` (section: For consumers), `README.md` (link); create `test/relationships-contract-docs.test.mjs`.

Test: `docs/relationships.md` covers each B27 item: finding and pinning both lists, the format and its versions, the resolution rule and both declaration forms, statuses and directions, and submitting and following a proposal. It also says that a division which moves the list updates this document in the same pull request.

Commit: `docs: complete the relationship list consumer contract`

**I5 boundary:** post the increment handoff. The developer then checks the build, ticks the build criteria, opens the build pull request and hands off to the user.

## Execution

The build is run by opencode with a local model, from `docs/detailed-implementations/relationship-master-list/build-handover-opencode.md`. Claude, through feature-dev, checks the result.
