# Steps every persona skill shares

Each persona skill names its phase id and its artefact. This page says how the shared steps run. Here `<n>` is the feature's parent issue number, `<slug>` is its folder under `docs/features/`, and `<phase>` is the persona's phase id.

## Finding the feature

If the user has not said which feature, run `node scripts/feature.mjs status` and ask which one. Then run `node scripts/feature.mjs status --feature <n>` to see its mode (full or lite) and its current phase.

Status also gives the feature's base, the branch its work merges into. When it prints `branch strategy: project, on project/<slug>`, the base is that project branch. With no such line the feature runs on trunk, and its base is the repository's default branch. `<base>` below means that branch. Read earlier artefacts, the ADRs, the ontology and the repo's AGENTS.md as they are on `origin/<base>`: run `git fetch origin`, then work on a branch made from `origin/<base>`, or read a file with `git show origin/<base>:<path>`.

## Gate check

Run `node scripts/feature.mjs gate --feature <n> --phase <phase>` before any work.

- Exit 0: the gate is open; carry on.
- Exit 2: the gate is closed. Show the printed reasons, say which skill or action meets each one, and stop. Do none of this phase's work. The only bypass is on GitHub: the gate-override label on the pull request, with the reason in its Narrative sections.
- Exit 1: GitHub could not be read. Show the message and stop. An error never counts as an open gate.

## Exit criteria

Show the user this phase's exit criteria: the checklist on its sub-issue in full mode, or its section of the parent issue in lite mode. As each one is met, tick it:

`node scripts/feature.mjs tick --feature <n> --phase <phase> --text "<the criterion, exactly as written>"`

## Frontmatter

Every feature artefact starts with a frontmatter block that holds only facts that never change. Progress stays on the issues, so never add a status, a phase-complete flag or a date here.

```
---
feature: <n>
slug: <slug>
phase: <phase>
sources: [<the earlier artefacts this one was generated from>]
---
```

- `phase` is the phase that owns the file: po for `01-vision.md`, analyst for `02-behaviours.md`, architect for `03-architecture.md`, and user for the three `05-*.md` files.
- `sources` lists the file names of the earlier artefacts this one was generated from, such as `[01-vision.md, 02-behaviours.md]`. The vision has none, so it has no `sources` key.
- The lite `feature.md` holds only `feature` and `slug`, because it covers every phase.

ADRs follow `../feature/templates/adr.md`. Run `node scripts/feature.mjs check-frontmatter --feature <n>` before every commit. It exits 2 and lists each problem when the frontmatter is missing or wrong. The required feature-gate check runs the same rules on the pull request.

## Staying on track

When something outside this phase's job comes up, park it with the feature-park skill and carry straight on here. Do not chase it.

## Opening the phase pull request

**Full mode.**
1. Work on a branch named `feature/<slug>/<phase>`, made from `origin/<base>`.
2. Run `node scripts/feature.mjs check-frontmatter --feature <n>` and fix what it reports by regenerating. Then commit the artefact, following the repo's AGENTS.md (its ontology checks run before every commit).
3. Push, then open the pull request with the GitHub REST API. Use the pushed branch for `head`
   and `<base>` for `base`. On the default branch GitHub honors the closing reference; on a
   project branch the feature-project workflow closes the sub-issue when the pull request merges.
   Put the pull request body in a scratch file.

   ```sh
   gh api -X POST 'repos/{owner}/{repo}/pulls' \
     -f "title=$pr_title" -f "head=$head_branch" -f "base=$base_branch" -F "body=@$pr_body_file"
   ```

   The body follows these rules.
   - starts with `Closes #<sub-issue>`;
   - carries the three Narrative sections, and the pull request gets the narrative-required label, whenever the phase made a decision (the vision, behaviours, architecture and plan phases always do);
   - ends with the AI-Fingerprint footer under a `## PR Metadata` heading, computed as AGENTS.md describes against `origin/<base>`, and recomputed after every push.

   When the narrative-required label applies, use the new pull request's `number` in
   `gh api -X POST 'repos/{owner}/{repo}/issues/<pr>/labels' -f 'labels[]=narrative-required'`.

**Lite mode.** Use the same REST command, Narrative rules and fingerprint for lite pull requests.
Omit the closing reference because the parent issue's checklist carries the status.
- The product owner, analyst and architect write their sections of `docs/features/<slug>/feature.md` on one branch, `feature/<slug>/design`. The architect opens the design pull request.
- The developer's plan step opens the plan pull request from `feature/<slug>/plan`. The plan criteria are ticked only after that pull request has been reviewed and merged.
- The developer's build step and the user share `feature/<slug>/build`. The user opens the build pull request.

## Handoff

Fill in `../feature/templates/handoff.md` (relative to the persona skill's folder), write it to a scratch file, and post it:

`node scripts/feature.mjs handoff --feature <n> --body-file <file>`

## Checkpoint

After the handoff, stop. Tell the user plainly that this is a checkpoint: the phase is handed over, and now is a good time to take a break. Name the next role and its skill, and say when it can start: once the pull request has been reviewed and merged in full mode, or once this phase's boxes are ticked in lite mode. Never start the next phase yourself.

## Review feedback

Reviewers write their comments as steering, not as changes to files. To apply them:
1. Read the review summaries, conversation and inline comments with these paginated REST calls. Replace `<pr>` with the pull request number.

   ```sh
   gh api --paginate 'repos/{owner}/{repo}/pulls/<pr>/reviews'
   gh api --paginate 'repos/{owner}/{repo}/issues/<pr>/comments'
   gh api --paginate 'repos/{owner}/{repo}/pulls/<pr>/comments'
   ```
2. Regenerate the affected parts of the artefact from them.
3. Commit and push to the same branch, and recompute the fingerprint.
4. Reply on the pull request saying what changed. To post a conversation comment, use
   `gh api -X POST 'repos/{owner}/{repo}/issues/<pr>/comments' -F "body=@$reply_file"` with the reply in a scratch file.

Nobody changes an artefact directly: every change comes from re-running a skill.

## Pushback

**Raising it.** When this phase finds a problem that belongs to an earlier phase, do not decide it here.
1. Fill in `../feature/templates/pushback.md` and write it to a scratch file.
2. Run `node scripts/feature.mjs pushback --feature <n> --from <this phase> --to <earlier phase> --body-file <file>`.

That reopens the earlier phase. Recording pushback is a checkpoint, so stop and suggest a break.

**Answering it (amendment mode).** When this phase has been reopened by pushback:
1. Read the pushback comment, which is on the sub-issue in full mode or on the parent issue in lite mode.
2. Regenerate only the affected parts of the artefact.
3. In full mode, open an amendment pull request from `feature/<slug>/<phase>-amend`, made from `origin/<base>`, into `<base>`, that closes the reopened sub-issue. In lite mode, regenerate the section and tick its boxes again.
4. In the handoff, list the later artefacts' items that trace to what changed.
5. Once the amendment has merged, run `node scripts/feature.mjs clear-pushback --feature <n> --phase <phase>`.
6. Run `node scripts/feature.mjs status --feature <n>`, and tell the user which later items need regenerating.
