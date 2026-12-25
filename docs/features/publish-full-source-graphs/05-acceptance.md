---
feature: 478
slug: publish-full-source-graphs
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Publish full source graphs: acceptance

**Feature:** [#478](https://github.com/jamiemitchellconsultants/division-ontology/issues/478) · **Phase:** [#484, User docs and acceptance](https://github.com/jamiemitchellconsultants/division-ontology/issues/484)

Every step with a known result is automated, and the commands report only misses. The tables below say in plain words what each check does. They are what to review and approve, and where to look when a check fails.

## What to run

| Where | Command | Needs | Expect |
| --- | --- | --- | --- |
| Local build | `npm ci && npm run --silent acceptance:graphs` | Node 24, Git, .NET SDK | `Working tree: clean`, every check `pass`, and `PASS — repository tests and full source graphs B1–B19, Q1–Q3` |
| Local workspace | `deploy/workspace/local/verify-source-gaps.sh` | Docker, Playwright's Chromium | The active snapshot, then its gaps |
| Local workspace, everything else | `deploy/workspace/local/smoke.sh` | The same | Exit 0 |
| Deployed, any division | `node test/acceptance/source-graphs-deployed.mjs read --repo <owner/division> --name "Your Name"` | `gh`, signed in | `PASS` |
| Deployed, from nothing | `node test/acceptance/source-graphs-deployed-run.mjs create`, then `run`, then `cleanup` | `gh`, signed in with permission to create and delete repositories | 11 steps `pass` |

The two workspace scripts start their own temporary stack and remove it. Run them one at a time.

The local checks use a small invented division. Ecommerce, Warehouse and Accounting each have a graph with a node that denotes their own `Order`, and reviewed links connect Ecommerce's and Warehouse's `Order` to the shared `BusinessOrder`. Commands run as separate processes with the network refused.

## What each check does

### Outcome 1: the repository holds everything a source's graph says

| Id | Walkthrough and expected result |
| --- | --- |
| B1 | Build the division with no setting that mentions graphs. Each source's collected graph has as many statements as its own graph files at the commit in the catalog, and inferred claims are still marked as inferred. |
| B2 | For every citation, compare the collected text with those lines of the source file, and the blob id with Git's: all match. Then collect an exported page: its title, address and cited line are there, and its other header line and an uncited line are not. |
| B3 | Collect a graph that cites a file in an excluded area. The citation is kept with status `excluded` and its text, both claims that rest on it are kept, and other citations say `covered`. |
| B4 | List the named graphs: core, links, source ontology, source graph and cited lines, and nothing else. A query for ontology terms gives the same answer with and without the graphs loaded. |
| B5 | All three sources claim their node denotes `Order`. The only links are still the two reviewed ones, there is no new equivalence, and the core still has one term. |

### Outcome 2: questions are answered from a clone alone

| Id | Walkthrough and expected result |
| --- | --- |
| B6 | Clone the division and run queries 1 to 4 from the guide. What Checkout talks to, which Warehouse decisions are accepted, which claims are inferred, and which areas are not covered all match the expected lists, with supporting text. |
| B7 | Run queries 5 and 6. Only Ecommerce and Warehouse have something linked to `BusinessOrder`; Accounting is absent although its label matches. Every claim that names those nodes is returned, checked against the sources. |
| B8 | The guide names the files, terms and statuses, has six queries that run, and is linked from the README. |
| B9 | Build again in another folder with the sources in another order: `graphs.nq` is identical. Cut its end off: the check fails and names it. |
| B10 | Change one label in a source's graph and build. The refresh is classed as automatic and may merge with no review. Empty the file: a fresh build refuses it. |

### Outcome 3: the workspace deploys from the repository alone

| Id | Walkthrough and expected result |
| --- | --- |
| B11 | Build a snapshot from a clone with no source to hand: every graph is available. The publish command refuses `--checkout`. In a running workspace, a snapshot built this way becomes active. |
| B12 | Delete every demo source and build a snapshot. Entities, claims, cited text, C4 mappings, bindings and impact input equal those recorded from the release before this feature. A C4 view draws with its bindings intact. The repository tests replay 40 recorded C4 commands. `smoke.sh` checks search, exploration and impact on screen. |
| B13 | Break one source's graph. The snapshot builds, shows that graph as unavailable with the reason, and still has its ontology. The gap shows in a running workspace. |
| B14 | Cite an excluded file. The snapshot builds with the whole graph, and one gap names the file, the lines and the area. The gap shows in a running workspace. |

### Outcome 4: knowledge outlasts its source

| Id | Walkthrough and expected result |
| --- | --- |
| B15 | The change needs a steward. Retire a registered source whose repository is deleted, and a granted one that is now broken: build and check pass, ontology, graphs and usage are unchanged, and both show as retired at their last commit. Put the first one back and un-retire it: it is read again. The notice shows in a running workspace. |
| B16 | Retire Warehouse and delete it. Build and check pass, all six answers are the same, and a snapshot builds. In a running workspace, a retired source's graph opens, with its cited file. |
| B17 | Break a granted source, then remove its access. Each time it is stale at its last commit, and `graphs.nq` does not change. |

### Outcome 5: a graph problem stays contained and visible

| Id | Walkthrough and expected result |
| --- | --- |
| B18 | Try five faults in turn: graph not enabled, absent, not Turtle, citing a changed file, and holding an address no tool can read. Each time the ontology is imported at the new commit, the status and reason are right, no older graph is used, and the other source is untouched. Fix it, and the graph returns. Separately, a build that cannot reach Git fails and changes nothing. |
| B19 | With one invalid, one missing and one available graph, both forms of the catalog show each status, and a reason for the first two. |

### Quality attributes

| Id | Kind | Check |
| --- | --- | --- |
| Q1 | Executable | Every statement and every cited line of the three linked sources matches the source, read with Git and N3 alone. The repository tests do the same for every other fixture source. |
| Q2 | Executable | Git refuses to reach GitHub in the environment these checks use, and a build without checkouts fails instead of finding another way. |
| Q3 | Executable | `combined.nq` is byte-identical, and the usage records equal those recorded from the release before this feature. |

### Deployed checks

`source-graphs-deployed-run.mjs` creates four temporary private repositories, repeats most of the walkthroughs above against them, and deletes one of them to prove B16. It deletes only repositories it created, and only when told to. Its steps are listed under [Results](#deployed).

`source-graphs-deployed.mjs read` changes nothing. It clones the division and works from the clone alone.

| Step | Check | Covers |
| --- | --- | --- |
| D1 | Both published files load in a SPARQL engine, and the six queries run | B6, B8 |
| D2 | Every source has a status, and exactly the available ones have a graph at the catalog's commit | B1, B4, B19 |
| D3 | Every evidence record has its cited text and coverage status | B2, B3 |
| D4 | A snapshot builds from the clone | B11, B13 |
| D5 | The `retired` list and the catalog agree | B15 |
| D6 | `graphs.nq` came from a merged, generated-only pull request that passed the merge policy | B9, B10 |
| D7 | Where no source needs reading, the clone passes its own check | B9 |

## Results

### Can the checks fail?

Yes. On 25 December 2026, nine defects were planted in turn in scratch copies, and the checks caught each one:

| Defect | Caught by |
| --- | --- |
| Every citation marked `covered` | B3 |
| Whole page header kept | B2 |
| Cited lines missing from a snapshot | B12 |
| Retired source still read | B15, B16 |
| Uncovered evidence not reported | B14 |
| Stale source loses its graph | B17 |
| Inferred claims dropped | B1, B6, B11 to B16, Q1 |
| Refresh does not compare `graphs.nq` | B10 |
| Reason missing from `catalog.md` | B19 |

The deployed check was also run on `f9f7314`, before `graphs.nq` was published. D1, D4, D6 and D7 failed, as they should.

### Local

Run on 25 December 2026 on `M5MBP.local` with Node v26.7.0, by Claude (automated).

- **Formal run:** `npm run --silent acceptance:graphs` at `a3945c1`, `Working tree: clean`. All 23 acceptance checks passed, and it ended with `PASS — repository tests and full source graphs B1–B19, Q1–Q3`.
- **Earlier acceptance suites:** all four still pass, 106 checks.
- **Workspace check:** pass. The page showed `evidence-uncovered`, `graph-unavailable` and `source-retired`, and the retired source's graph opened.
- **`smoke.sh`:** pass on `a182aaa`, run by James Mitchell.

| Id | Local check | In a running workspace | Deployed |
| --- | --- | --- | --- |
| B1 | pass |  | pass, steps 1 and 2 |
| B2 | pass |  | pass, step 2 |
| B3 | pass |  | pass, step 8 |
| B4 | pass |  | pass, step 3 |
| B5 | pass |  | pass, step 3 |
| B6 | pass |  | pass, step 4 |
| B7 | pass |  | pass, step 4 |
| B8 | pass |  | pass, step 4 |
| B9 | pass |  | pass, step 6 |
| B10 | pass |  | Not run: needs GitHub Apps |
| B11 | pass | pass, local and deployed | pass, step 5 and the published workspace |
| B12 | pass | pass, `smoke.sh` | pass, step 5, for the snapshot and a C4 view |
| B13 | pass | pass | pass, step 7 |
| B14 | pass | pass | pass, step 8 |
| B15 | pass | pass, local and deployed | pass, step 10, for a registered source |
| B16 | pass | pass, local and deployed | pass, step 11 and the published workspace |
| B17 | pass |  | Not run: needs a granted source, and so a GitHub App |
| B18 | pass |  | pass, steps 7 and 9 |
| B19 | pass |  | pass, steps 2 and 7 |
| Q1 | pass | | pass, step 2 |
| Q2 | pass | | pass, step 4 |
| Q3 | pass | | Local only: it compares with a recording made by the earlier release |

**Approval of the executable checks:** given by James Mitchell on 25 December 2026, from the descriptions above.

### Deployed

Run on 25 December 2026 from `M5MBP.local`, by Claude (automated), with James Mitchell's approval to create the repositories.

**Environment.** Four temporary private repositories on GitHub under `jamiemitchellconsultants`, holding only the invented test data: `source-graphs-acceptance-division`, made from this template, and `-ecommerce`, `-warehouse` and `-accounting`. The run itself deleted Warehouse, and James Mitchell approved deleting the other three once the results were recorded. The division has no GitHub Apps, so `dist/` was built and merged by hand, as the [runbook](05-runbook.md#upgrade-a-division) describes for that case.

`source-graphs-deployed-run.mjs run` passed every step:

| Step | Covers | Result |
| --- | --- | --- |
| 1 | B1 | The graphs were collected from GitHub and published by a pull request |
| 2 | B1, B2, B19, Q1 | 2,715 statements and 194 cited texts equal the sources |
| 3 | B4, B5 | Five kinds of named graph, and only the two reviewed links |
| 4 | B6, B7, B8, Q2 | The six questions are answered from a fresh clone, with Git refused the network |
| 5 | B11, B12 | A snapshot and a C4 view build from the clone alone, with every binding intact |
| 6 | B9 | A second build from GitHub, in another clone, gives the same files |
| 7 | B13, B18, B19 | A broken graph is shown as invalid with its file, and blocks nothing |
| 8 | B3, B14 | Two citations are marked unknown and reported as gaps, and the snapshot still builds |
| 9 | B18 | Once mended, the graph comes back |
| 10 | B15 | Warehouse is retired and its repository deleted. Everything it published is still there. |
| 11 | B16 | The six questions have the same answers, and a snapshot builds |

The first attempt stopped at step 4. The script had not replaced the source names in queries 1 and 2, as the guide tells a reader to. The script was corrected and the run resumed; the product did not change.

Afterwards, on the division at `6195fec`:

- **A workspace** was published from a fresh GitHub clone into a temporary local stack, and became active. It showed Warehouse as retired at its last commit, and Warehouse's graph opened with its cited file, although the repository no longer exists.
- **`source-graphs-deployed.mjs read --no-apps`** passed its five checks. D6 was not checked: the merge policy needs a GitHub App to read private sources.
- **The division's own test job** passed on all four of its pull requests.

This template was checked too: `read` passed all seven checks at `b5a0e9b`, including D6, because [#500](https://github.com/jamiemitchellconsultants/division-ontology/pull/500) is a generated-only pull request that passed the merge policy.

**Not covered on GitHub:** automatic merging by the sync (B10), and a stale or retired granted source (B17, part of B15). Both need the two GitHub Apps. The local checks cover them with real Git repositories and the real merge policy code.
