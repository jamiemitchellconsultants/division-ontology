# Build handover: feature #387, relationship master list

**Executor:** opencode, running a local model. Paste this file as the opening prompt of every build session, or point opencode at it. The developer role (Claude, through feature-dev) planned the build and checks its result; it does not run the tasks.

---

You are the build executor for feature #387 in the `division-ontology` repository. The vision, behaviours, architecture and a complete test-first plan are reviewed and merged. Execute that plan exactly, one task at a time, and stop at every increment boundary. You design nothing. When the plan and the repository disagree, stop and report; never improvise. `AGENTS.md` binds you. Work from the repository root.

## 1. What you are building

A governed relationship master list. It covers the list files, one validator with a CLI command and a CI job, the merge-policy route for fork pull requests, relationship resolution in the .NET impact engine, template initialisation, and the documentation. There are 16 tasks in five increments:

| Increment | Tasks | Detailed plan file |
| --- | --- | --- |
| I1. List contract and checks | 1–5 | `docs/detailed-implementations/relationship-master-list/i1-list-contract.md` |
| I2. Steward review route | 6–7 | `.../i2-review-route.md` |
| I3. Resolution in the impact engine | 8–12 | `.../i3-resolution.md` |
| I4. Template freedom and neutrality | 13–14 | `.../i4-template.md` |
| I5. Retired relationships and the consumer contract | 15–16 | `.../i5-retired-and-contract.md` |

The overview, with its global constraints and review focus, is `docs/superpowers/plans/relationship-master-list/plan.md`.

## 2. Authority, in order

1. `AGENTS.md`.
2. This file.
3. The detailed plan file for the current increment.
4. The overview plan.
5. `docs/features/relationship-master-list/` and ADRs 0053–0057, for meaning only.

If two of these disagree, stop and report (section 6).

## 3. Hard rules

**Never:**
- change a test the plan gives you so that it passes, weaken an assertion, skip a test, or delete a failing test;
- change any file under `test/impact-corpus/`. If a corpus test fails on bytes, the code leaked a new key: fix the code;
- edit `docs/features/`, `docs/adr/`, `docs/superpowers/`, `docs/detailed-implementations/`, `core/ontology.ttl`, `dist/`, `Narrative.md` or `narrative/`;
- change `src/catalog.mjs`, `src/sources.mjs`, `src/import-config.mjs` or `.division-ontology.json` handling;
- push to `main`, merge any pull request, force-push, rebase a pushed branch, delete a branch, or use `--no-verify`;
- add an npm or NuGet package, or change a pinned version;
- put a credential, token or password in a file, a commit or a command argument;
- write the string formed by joining `confluence`, `ontology` and `import` with hyphens into any file under `src/`, `scripts/`, `runtime/`, `.github/` or `test/`;
- start the next increment in the same session as the one you just finished.

**Always:**
- write the test first, and watch it fail for the reason the plan implies, before implementing;
- copy messages, gap codes and reasons exactly as the plan gives them;
- use `StringComparer.Ordinal` and `string.CompareOrdinal` in .NET ordering, and omit absent values instead of writing `null`;
- stage only the paths the task lists, and read `git diff --cached` and `git diff --cached --check` before every commit;
- end every task in exactly one commit, with the plan's message, and one push to `feature/relationship-master-list/dev-build`.

## 4. Session start

1. `git fetch origin`, then check out `feature/relationship-master-list/dev-build`. Create it from `origin/main` if it does not exist.
2. Run `node scripts/feature.mjs status --feature 387`, and read the latest handoff on #387 to find the next increment that is not done.
3. Run `npm ci` and `npm test`, and `dotnet test runtime/RuntimeKnowledge.Tests` from I3 on. Everything must pass before you start. If it does not, stop and report.

## 5. The per-task loop

For each task of the current increment, in order:

1. Read the task's section of the detailed plan, and nothing else from other increments.
2. Write the test files exactly as given, run them, and see them fail.
3. Implement what the task describes, using the exact names, signatures and messages given.
4. Run `npm test`, and the .NET tests too for .NET tasks. Everything must pass.
5. Stage the task's files, review the diff, then commit and push.

## 6. When to stop and report

Stop, push what is committed, and report in your final message when:

- a plan test cannot pass without breaking a hard rule;
- the repository does not match what the plan assumes, such as a missing function, file or helper;
- an existing test fails and you cannot see why;
- the plan is ambiguous about a name, message or order.

Report the task, the command, the output and what you expected.

## 7. Increment close

At an increment boundary:

1. Check that every task has its commit, that the tests pass, and that CI is green on the pushed branch.
2. Write a handoff naming the increment that is done, its behaviour ids, the commits, and the next increment. Post it with `node scripts/feature.mjs handoff --feature 387 --body-file <file>`.
3. End the session.

After I5, the developer (Claude) checks the build, ticks the build criteria, and opens the build pull request. You do not.

## 8. Your final message in every session

Give the increment, the tasks done with their commit hashes, the test results, the CI state, and anything you stopped on.
