---
feature: 387
slug: relationship-master-list
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Relationship master list runbook

**Feature:** [#387](https://github.com/jamiemitchellconsultants/division-ontology/issues/387)

Nothing new is deployed: the lists are files in this repository, and every check runs where the repository already runs. The environments are:

| Environment | What it is | Used by acceptance |
| --- | --- | --- |
| Local build | A clean checkout on a contributor's or steward's machine, with Node 20 or later, git and the .NET SDK for the impact engine | `npm run acceptance:relationships` |
| Deployed | The public repository `jamiemitchellconsultants/division-ontology` on GitHub: `main` read through the contents API, and pull requests checked by the `test`, `relationships` and `merge-policy` jobs | `test/acceptance/relationships-deployed.mjs` |

## Deploy

Publishing is merging. A change to `relationships/master-list.json` or `relationships/test-list.json` is live for readers from its merge commit on.

1. Confirm that the repository ruleset on `main` requires `merge-policy`:

   ```bash
   gh api repos/jamiemitchellconsultants/division-ontology/rules/branches/main --jq '.[] | select(.type=="required_status_checks") | .parameters.required_status_checks[].context'
   ```

   Expected: `test`, `ai-fingerprint` and `merge-policy`.
2. Confirm that the stewards in `division.json` own `/relationships/` in `.github/CODEOWNERS`. Before the [automation setup](../../automation-setup.md), code-owner review is what requires a steward.
3. Know how an approval reaches `merge-policy`. The check runs when a pull request is opened, pushed or edited. After the [automation setup](../../automation-setup.md), the `review-recheck` workflow reruns it every five minutes, so an approval takes effect on its own. Before that setup, or while `review-recheck` is disabled, the steward reruns the check after approving:

   ```bash
   gh run rerun "$(gh api "repos/jamiemitchellconsultants/division-ontology/commits/<head sha>/check-runs?check_name=merge-policy" --jq '.check_runs[0].details_url' | sed 's#.*/runs/\([0-9]*\)/.*#\1#')" --repo jamiemitchellconsultants/division-ontology
   ```

   On 10 December 2026 the setup was not done: there were no Actions variables or secrets, and `review-recheck` and `sync-catalog` were disabled.

**A new division from the template.** Run `node scripts/init-division.mjs --namespace <namespace> --steward <login> [--steward <login>] [--empty-relationship-list]` as [Agents start here](../../agents-start-here.md) describes. It rewrites both lists into the new namespace, or with `--empty-relationship-list` writes a real list with no entries. Run `node src/cli.mjs relationships check`; expected: `relationships: ok`. Commit the result directly as the initialisation commit, not as a pull request.

## Operate

| Task | Command or action | Expected |
| --- | --- | --- |
| Check the lists as they stand | `node src/cli.mjs relationships check` (also part of `npm run check`) | `relationships: ok`, exit 0 |
| Check a change against its base | `node src/cli.mjs relationships check --base origin/main` | `relationships: ok`; otherwise one line per problem, `<file>: <entry>: <problem>`, exit 1 |
| Read the list at a commit | `gh api -H 'Accept: application/vnd.github.raw+json' 'repos/<owner>/<repo>/contents/relationships/master-list.json?ref=<commit>'` | The same bytes every time; not found means "no list" |
| Review a proposal | Read the pull request's "Relationship proposal" section and the `merge-policy` job summary, then approve or close with a reason, following `GOVERNANCE.md` | `merge-policy` passes only with a current steward approval and no problems |
| Retire an entry | Set `"status": "retired"`, optionally `replacedBy` and `retirementReason`; change nothing else | The check passes; readers at earlier commits still see it current |
| Trace impact with the list | `npm run c4 -- paths --catalog-commit <sha> --registry-commit <sha> --checkout <id>=<path> --output <dir> --start <id>=<node>` | `paths.json` carries `masterList` (commit and SHA-256), and gaps such as `unlisted-relationship`, `retired-relationship` and `invalid-relationship-declaration` |

**Health checks.**

- On every pull request: the `relationships` job (early feedback) and the `merge-policy` check (the trusted verdict) both report on the pull request.
- On `main`: `node test/acceptance/relationships-deployed.mjs read` ends with `PASS — 11 deployed checks (read)`.

## Recover

| Symptom | Action |
| --- | --- |
| `merge-policy` still fails after a steward approved | The approval must be on the current head commit. After the automation setup, wait five minutes or run `gh workflow run review-recheck.yml --repo jamiemitchellconsultants/division-ontology`. Before it, rerun the failed `merge-policy` run from the pull request's Checks tab, or with `gh run rerun <run id>` (Deploy, step 3). |
| A fork's `relationships` job waits for approval | Expected for first-time external contributors. `merge-policy` still checks the lists without approval. A steward may approve the run for earlier feedback. |
| An entry merged with a wrong definition | Open a pull request that rewords the definition. A steward approves it. |
| An entry merged with a wrong name, IRI or direction | Retire it with `replacedBy` naming a new, correct entry in the same pull request. Entries are never deleted, so reverting the merge is refused by the check. |
| Packaging fails with `invalid relationship master list` | The list on the catalog commit is unusable. Fix it in a pull request; until then, trace at an earlier catalog commit. |
| A source's names do not resolve | Check its declaration: `relationshipNames` in its `sources.json` entry, or `.division-relationships.json` in a granted source. The trace reports `invalid-relationship-declaration` for an invalid one. |

**Rollback.** Revert the pull request that introduced the problem. For list content, the only safe rollback is forward: reword, or retire and replace, because deleting an entry or reusing its name or IRI is refused.
