---
status: accepted
date: 2026-12-20
feature: 441
---

# 0064 — Let trusted users relax the usage projection

Feature: docs/features/usage-projection/

## Context

The behaviours were amended on 20 December (U17): the people who run a division and own its sources are skilled, technical and trusted, so the projection blocks only where data integrity, consent or security needs it, and otherwise gives a default, an option or a warning. The amendment changed B7 and B16 (evidence outside covered areas is filtered, never a reason to refuse a graph), added B25 (consent problems are reported), B26 (a granted owner can name the divisions consent covers) and B27 (stewards can choose the usage kinds), and kept three blocks: only an explicit yes gives consent, a source owner confirms before a registered source's consent is set, and every evidence entry's blob id and line range are verified.

ADRs 0060 to 0062 were written for the stricter behaviours. Each relaxation below names the decision it changes. The format of `dist/usage.json` does not change: version 1 keeps exactly the fields, values and reason codes ADR 0060 sets out, so confluence-ontology-import#112 needs no change.

## Decision

1. **Evidence outside covered areas is filtered, not refused** (B7, B16; changes ADR 0062 decisions 3 and 4). `loadSourceGraph` gains an option, `allowUncoveredEvidence`, off by default. With it on, the loader still verifies every evidence entry's blob id and line range, and still refuses a graph that is invalid in any other way, but it no longer throws because evidence lies outside covered areas. Only the projector turns it on. C4 views and impact analysis call the loader without it and behave exactly as before. The projector's existing per-entry coverage check then drops each uncovered entry, an assertion left with no covered evidence counts under `leftOut.noCoveredEvidence`, and the build log gives each source's count of dropped entries.
2. **A consent problem is reported** (B25; changes ADR 0061). For a registered source, `publishUsage: true` gives consent, `false` or no key gives `consent-absent`, and any other value gives `consent-invalid`; the build log names the source and the value's type. `loadSources` still ignores the key and never throws because of it. For a granted source, `.division-usage.json` gives a clear answer when it is a regular file of at most 16 KiB holding a JSON object with `schemaVersion` 1 and a boolean `publishUsage`. Other keys no longer make it invalid: the answer stands and the build log names the keys it did not use. Anything else, including a file that is not JSON, a missing or non-boolean `publishUsage` and a `schemaVersion` other than 1, gives `consent-invalid`, and the build log says which. A consent problem never fails the build and never changes the catalog import.
3. **A granted owner can name the divisions** (B26; changes ADR 0061 Scope). `.division-usage.json` may hold `divisions`, a list of division namespaces. When it is present, consent applies only in a division whose `division.json` namespace equals one of them exactly. In any other division the source is `not-published` with `consent-absent`, its graph is not read, and the build log says that the consent names other divisions. An empty list means no division. A list that holds anything but strings gives `consent-invalid`. Without the key, consent covers every division the repository is granted to, as before.
4. **Stewards can choose the usage kinds** (B27; changes ADR 0060 Records). `division.json` may hold `usageKinds`, a non-empty list of distinct absolute kind IRIs. When it is present, an assertion is included when its subject or object has one of those kinds, in place of the five defaults, and `leftOut.noUsageKind` counts against the same list. `validateDivision` accepts the key and refuses a malformed list, because `division.json` is reviewed configuration that every build reads. A kind outside the Ontology Kit schema is allowed, so a later kit's kinds can be used, and the build log notes it once. `division.json` is already steward-governed by the merge policy and code owners, so the choice needs no new approval rule. Decision records do not depend on the list: a decision node is always a record (B10).
5. **Large graphs are read without a hard ceiling in the way** (Q1; changes the plan's finding on ADR 0062 decision 5). Git output is read with a 1 GiB buffer by default, and `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` sets another size for a division that needs one. Output beyond the buffer is still a git failure that fails the build, as ADR 0062 decision 3 requires, and the message names the variable.
6. **Line counts sit beside the evidence entries** (corrects ADR 0062 decision 5 to match the approved plan). The loader returns them as `graph.lineCounts`, a map from path to count, rather than as a field on each evidence entry, because `src/c4/impact-input.mjs` passes evidence entries to the .NET impact engine as they are. The projection's `lineCount` value is unchanged.

**Kept as blocks**, each for the reason given:

- Only `publishUsage: true` gives consent, and consent is never inferred (consent).
- An agent gets the source owner's confirmation before it sets a registered source's consent (consent, ADR 0061).
- A granted consent file must be a regular file of at most 16 KiB (security: the build reads files from repositories it does not control).
- Every evidence entry's blob id and line range are verified, in tolerant mode too (data integrity, B6).
- A stale granted source's entry is carried only when its commit matches the carried commit (data integrity, ADR 0062 decision 6).
- A git or file system failure fails the build (data integrity: routine sync pull requests can merge automatically, so a temporary fault must not replace published state).
- Consent for a granted source stays in its own file (compatibility: `.division-ontology.json` rejects unknown keys in divisions on older template copies, ADR 0056).
- The projection's format stays closed (issue 39 decision 2).

## Consequences

- `leftOut.noCoveredEvidence` can now be above zero for a graph the Ontology Kit's own checker refuses, which is what B9 was written for.
- The projection does not record which usage kinds produced it. A reader that needs to know reads `division.json` at the same division commit, which it already pins (ADR 0060, reading at a commit). Because each node carries its kind IRI, the records can still be read without it, so this is not a format change.
- A granted owner who limits consent to named divisions must keep the list up to date when the repository is granted to a new division. A division the list does not name sees the source as not published, and its build log says why.
- A typo in a granted file's extra keys, or in a division namespace, can no longer make consent invalid, but it can make a key do nothing. The build log is where the owner or steward sees it.
- C4 views, impact analysis and the Ontology Kit's own checker still refuse evidence outside covered areas.

## Alternatives considered

- **Make tolerant loading the default for every caller.** One behaviour everywhere, but C4 views and impact analysis are outside this feature and their behaviours rely on the refusal.
- **A new schema version of `.division-usage.json` for `divisions`.** Clearer versioning, but a version 1 file with extra keys is now accepted anyway, and owners would have to change a working file to gain an optional key.
- **Record the usage kinds in `dist/usage.json`.** Lets a reader see them without a second file, but it is a format change that confluence-ontology-import#112 would have to absorb, for information that the same division commit already holds.
- **Warn, instead of refusing, on a malformed `usageKinds` list.** Gentler, but the build would have to guess what the stewards meant, and a guess decides what is published.
- **No buffer limit at all.** Simplest, but one oversized source could exhaust the runner's memory; a large default with an override keeps the failure clear.
