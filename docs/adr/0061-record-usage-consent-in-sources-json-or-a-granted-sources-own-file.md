---
status: accepted
date: 2026-12-20
feature: 441
---

# 0061 — Record usage consent in `sources.json`, or in a granted source's own file

Feature: docs/features/usage-projection/

## Context

Usage is published only with UsageConsent, off by default (B11). A registered source's consent is reviewed with its registration under steward approval (B12); a granted source's owner gives it alone, and it must never make the source invalid in a division running an older copy of the template (B13, U5). `.division-ontology.json` rejects unknown keys in every division a source is granted to, which is why ADR 0056 put the relationship name declaration in its own file. Withdrawing consent must take effect at the next build (B14).

## Decision

- **Registered source:** an optional `"publishUsage": true` on its `sources.json` entry. Only the JSON value `true` gives consent. `false`, or no key, means `not-published` with reason `consent-absent`; any other value means `not-published` with `consent-invalid`, and the build log names the source (B25; amended by ADR 0064). `loadSources` ignores the field and never throws because of it, so a mistaken value can never stop the catalog build. A change to `sources.json` is already steward-governed by the merge policy and code owners, so consent needs no new approval rule (B12).
- **Granted source:** an optional file at the source repository's root, `.division-usage.json`, read from the verified checkout at the commit being imported:

  ```json
  { "schemaVersion": 1, "publishUsage": true }
  ```

  `schemaVersion` 1 and `publishUsage` a boolean, in a regular file of at most 16 KiB, the same limit as `.division-ontology.json`. An optional `divisions` list limits consent to the divisions it names (B26), and other keys are reported in the build log without changing the answer (B25); both amended by ADR 0064. A missing file, or `publishUsage: false`, gives `consent-absent`. Content that does not give a clear yes or no gives `consent-invalid`. Either way the source is `not-published`, and its catalog import is unaffected: `parseImportConfiguration` and import status do not change.
- **Scope.** Without a `divisions` list, a granted source's consent covers every division the repository is granted to (U6). With one, it covers only the divisions named (B26, ADR 0064). The source owner documentation says so, and says that earlier projections stay in each division's git history after consent is withdrawn (B14).
- **Agents** asked to onboard a source, or to set `publishUsage`, get the source owner's confirmation that its usage may be read by everyone who can read the division, using the visibility wording of ADR 0058, before they open the pull request (B12).

## Consequences

- A division on an older template copy never reads `.division-usage.json`, so the file can never make a source invalid there (B13).
- Consent takes effect at the source commit the build imports: a granted owner's new file reaches the projection with the next sync that reads that commit.
- A carried stale granted source cannot be re-read, so a withdrawal made after its access was removed is not seen; its last published records are carried unchanged (B22, ADR 0062). Removing a source from the division drops it entirely.

## Alternatives considered

- **A key in `.division-ontology.json`.** Simplest for owners, and issue 39 decision 3 gave it as an example, but it would make the source invalid in every older division it is granted to. Rejected for the reason ADR 0056 records.
- **Reuse `.division-relationships.json`.** One file fewer, but it ties two unrelated owner decisions together, and that file's schema is closed at version 1.
- **Per-division consent in the granted file.** More precise, but owners would have to know every division's namespace. First rejected because no owner had asked for it (U6); adopted as an optional key by ADR 0064 after the behaviours were amended (B26).
- **Validate `publishUsage` in `loadSources`.** A wrong value would fail every build of the catalog, not just the review. Rejected, as ADR 0056 rejected it for declarations.
