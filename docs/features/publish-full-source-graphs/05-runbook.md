---
feature: 478
slug: publish-full-source-graphs
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Publish full source graphs: runbook

**Feature:** [#478](https://github.com/jamiemitchellconsultants/division-ontology/issues/478)

There is no new service, credential or schedule. The division build writes one more generated file, `dist/graphs.nq`, and the workspace is published from a clone of the division repository. [Source graphs in the division repository](../../source-graphs.md) describes the file.

| Environment | What it is | Checked with |
| --- | --- | --- |
| Local build | A clean checkout with Node 24, Git and the .NET SDK. The workspace check also needs Docker and Playwright's Chromium. | `npm run acceptance:graphs` and `deploy/workspace/local/verify-source-gaps.sh` |
| Deployed | A division's repository on GitHub, with its workspace where it has one. [The acceptance record](05-acceptance.md#deployed) names the one used. | `test/acceptance/source-graphs-deployed.mjs read` |

## Deploy

### Upgrade a division

Do these in order. The running workspace keeps its current snapshot until the last step.

1. Merge the template change into the division repository.
2. Run one sync, and let its pull request merge. It adds `dist/graphs.nq`, and the state and graph columns in `dist/catalog.md`.

   ```bash
   gh workflow run "Sync division catalog" --repo <owner/division>
   ```

3. Check the result. Every line should say `pass`.

   ```bash
   node test/acceptance/source-graphs-deployed.mjs read --repo <owner/division>
   ```

   Add `--no-apps` if the division has no GitHub Apps. Its merge policy cannot then read private sources, so that one check is skipped.

4. Publish the workspace from a clone, as below.

In this template the sync is turned off. Refresh `dist/` by hand on its own branch: run `npm run build` and `npm run check`, make the pull request body with `node src/refresh-body.mjs prepare <file>` and then `finalize <file> <fingerprint>`, and open a pull request that changes only `dist/`. If the shared core changed too, a steward approves it. When `Recheck division reviews` is turned off, as it is here, the `Division merge policy` run then has to be re-run by hand.

### Publish a workspace

You need a clone of the division repository at the commit to publish. You need no source checkout and no access to any source.

```bash
npm run workspace:publish -- --division-root /absolute/path/to/clone --registry-commit <sha>
```

`--catalog-commit` defaults to the clone's `HEAD`. Give `--registry-commit` when the division has C4 mappings or bindings; it is usually the same commit. `--checkout` is no longer accepted.

## Operate

| Task | Do this | Expect |
| --- | --- | --- |
| See each source's graph | Open `dist/catalog.md`, **Sources** | A state (`current`, `stale` or `retired`) and a graph status, with the reason when there is no graph |
| Check `dist/` is current | `npm run check`, with `--checkout owner/repo=/path` for sources you read locally | Exit 0, or `generated outputs are stale:` and the file names |
| Retire a source | Add its id to `retired` in `sources.json`. Keep its own entry and links file. A steward approves. | The next build does not read it, and the catalog shows `retired` |
| Bring it back | Remove its id from `retired` | The next build reads it as usual |
| Add a C4 binding | Merge the binding, then let one sync run before you publish a snapshot | The sync collects the lines it cites. Until then the snapshot reports the binding as stale. |

**Health checks**

- A division on GitHub: `source-graphs-deployed.mjs read` ends with `PASS`.
- A running workspace: **Coverage gaps** on the inventory page lists only gaps you expect.
- This template: `npm run --silent acceptance:graphs` ends with `PASS`, and `deploy/workspace/local/smoke.sh` exits 0.

## Recover

| What you see | What to do |
| --- | --- |
| A source's graph is `invalid` | The reason names the file, and the citation when one is wrong. The source's owner fixes it, and the next sync collects the graph again. Its ontology and every other source stay published. |
| `graph-not-enabled` or `graph-absent` | The source has no graph at that commit. Nothing is wrong unless you expected one. |
| `graph-not-collected` | The source was last published before this feature and has not been read since. Restore access and sync. If it has gone, its ontology stays, but its graph cannot be recovered here. |
| The build fails because a registered source cannot be read | If it is temporary, wait and run it again. If the repository has gone, retire the source. |
| `a source with no published version cannot be retired` | The id is misspelt, or the source never reached `dist/`. Correct it, or remove the source's entry instead. |
| `a retired registered source keeps its sources.json entry` | Put the entry back beside the `retired` list. |
| `dist/graphs.nq cannot be read` | The file was edited or damaged. Restore `dist/` from the last good commit, then build again. |
| `published before source graphs were collected` when you publish | Run one sync, then publish the commit it produces. |
| `inspecting … needs --checkout` from a C4 command | You named an inspected file. Pass `--checkout` for that file's source only. See [#494](https://github.com/jamiemitchellconsultants/division-ontology/issues/494). |

### Roll back

- **A workspace snapshot:** activate the previous one with `npm run workspace:publish -- activate <digest>`.
- **A bad refresh:** revert its generated-only pull request, then sync. Reverting also takes stale and retired sources back to what they held then.
- **The feature:** revert the template change, then refresh `dist/`. The earlier release ignores the `retired` list, so it reads those sources again, and its build fails if a registered one has gone. It also needs a checkout of every source to publish a workspace.
