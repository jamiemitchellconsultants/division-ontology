---
feature: 441
slug: usage-projection
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Usage projection runbook

**Feature:** [#441](https://github.com/jamiemitchellconsultants/division-ontology/issues/441)

Nothing new is deployed: the projection is `dist/usage.json`, one more generated file written by the division build beside `dist/catalog.json`, `dist/catalog.md` and `dist/combined.nq`. It is published by merging a generated-only pull request, like the catalog. The environments are:

| Environment | What it is | Used by acceptance |
| --- | --- | --- |
| Local build | A clean checkout with Node 20 or later and git. The .NET SDK is needed only for the impact engine tests, which this feature does not change | `npm run acceptance:usage` |
| Deployed | The public repository `jamiemitchellconsultants/division-ontology` on GitHub: `dist/usage.json` on `main`, read through the contents API, and generated-only pull requests checked by the `test` and `merge-policy` jobs | `test/acceptance/usage-projection-deployed.mjs read` |

## Deploy

Publishing is merging. A projection is live for readers of the division repository from the merge commit of the generated-only pull request that writes it.

1. Merge the authored change first: builder code, a `sources.json` consent, or `usageKinds` in `division.json`. A granted source's `.division-usage.json` needs no division change.
2. Refresh `dist/`. After the [automation setup](../../automation-setup.md), the `Sync division catalog` workflow does this on its schedule, or now with:

   ```bash
   gh workflow run sync-catalog.yml --repo jamiemitchellconsultants/division-ontology
   ```

   Its pull request changes only `dist/`. It merges automatically when the refresh is `automatic` and a trusted fresh build matches every generated file, the projection included; otherwise it needs a current steward approval.
3. While `sync-catalog` is disabled, refresh by hand from a clean checkout of `main` on a new branch, and open a pull request that changes only `dist/`:

   ```bash
   git switch -c dist-refresh origin/main
   node src/cli.mjs build
   node src/cli.mjs check
   node src/refresh-body.mjs prepare   # then finalize; paste the body into the pull request
   git add dist && git commit -m "chore(dist): refresh generated files"
   ```

   Expected: `check` passes and `git diff --stat origin/main` lists only `dist/` files. Sources that need clean checkouts are read as `README.md` describes.
4. If the refresh is `review`, a steward approves it. While `review-recheck` is disabled, the steward reruns the failed `merge-policy` run after approving, from the Checks tab or with `gh run rerun <run id>`.
5. After it merges, run the deployed check below.

On 21 December 2026 `sync-catalog` and `review-recheck` were disabled, so the first projection was published by hand as [#474](https://github.com/jamiemitchellconsultants/division-ontology/pull/474), a `review` refresh because core moved from 0.4.0 to 0.8.0 since the last committed `dist/`.

## Operate

| Task | Command or action | Expected |
| --- | --- | --- |
| Build the projection | `node src/cli.mjs build` | `dist/usage.json` written beside the catalog; one build log line per consent problem, unused consent key, dropped evidence, or unknown usage kind |
| Check it is current | `node src/cli.mjs check` (also in `npm run check`) | Exit 0; otherwise `generated outputs are stale: … usage.json` |
| See each source's state | `node -e 'for (const s of require("./dist/usage.json").sources) console.log(s.id, s.status, s.reason ?? "", s.stale ? "stale" : "", s.records.length)'` | One line per catalog source |
| Opt in a registered source | Add `"publishUsage": true` to its `sources.json` entry in a pull request, after the source owner's written confirmation | `merge-policy` requires a current steward approval; the next refresh lists the source `available` |
| Opt in a granted source | The owner commits `.division-usage.json` with `{ "schemaVersion": 1, "publishUsage": true }` | The next refresh lists it `available`; no division change |
| Choose usage kinds | Add `usageKinds` to `division.json` in a steward-approved pull request | Every source is projected against the list; a kind outside the Ontology Kit is noted once in the build log |
| Build a very large source | `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB=2048 node src/cli.mjs build` | Git output up to that size is read; the default is 1 GiB |

**Health checks.**

- On every generated-only pull request: `test` and `merge-policy` pass, and the pull request changes only `dist/`.
- On `main`: `node test/acceptance/usage-projection-deployed.mjs read` ends with `PASS — 9 deployed checks (read)`.
- In the build log: no `consent-invalid` or `graph-invalid` line you did not expect.

## Recover

| Symptom | Action |
| --- | --- |
| `check` reports `usage.json` stale | A source commit, a consent or `division.json` changed since the last refresh. Refresh `dist/` (Deploy, step 2 or 3). Never edit `dist/usage.json` by hand. |
| A source is `not-published` with `consent-invalid` | Its consent is present but not a clear yes or no. The build log line names the source and the problem. Fix `publishUsage` in `sources.json` (registered) or `.division-usage.json` (granted), then refresh. |
| A granted source is `not-published` with `consent-absent` although it has a consent file | The file's `divisions` list does not name this division's namespace exactly; the build log says so. The owner adds the namespace or removes the list. |
| A source is `invalid` with `graph-invalid` | The build log has the loader's message. The source owner fixes the graph in their repository; the catalog and every other source keep publishing meanwhile. |
| A source is `unavailable` | `graph-not-enabled` or `graph-absent`: the source has no graph at its commit. `source-not-readable`: it is stale and has no earlier usage to carry. |
| The build fails naming `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` | A source's graph or evidence files exceed the git buffer. Rerun with a larger value. |
| The build fails on `usageKinds` | The list in `division.json` is malformed (empty, duplicated or not absolute IRIs). Fix it in a pull request. |
| An owner withdraws consent | The next refresh lists the source `not-published` with no records. Earlier projections stay in git history; tell the owner so. |
| A generated-only refresh waits on `merge-policy` after approval | Rerun the failed `merge-policy` run (Deploy, step 4). |

**Rollback.** Revert the authored pull request that caused the problem (builder, consent or `usageKinds`), then refresh `dist/`. Reverting a generated-only pull request alone leaves `check` failing until the next refresh, because `dist/` would no longer match the sources.
