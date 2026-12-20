# Private division option — detailed implementation plan, increment 1

**Inputs:** [feature.md](../../features/private-division-option/feature.md) (vision, behaviours B1, B3, B6, B8 and Q1, uncertainties U1–U13, architecture and traceability), [ADR 0058](../../adr/0058-word-publication-statements-for-any-division-visibility.md), [ADR 0059](../../adr/0059-read-division-visibility-live-when-onboarding-a-source.md) and the [task plan](../../superpowers/plans/private-division-option/plan.md).

**Build rule:** Start on `feature/private-division-option/build`, made from `origin/main`, only after the plan pull request is reviewed and merged. Run Tasks 1–4 in order, test first. Each task: change the test, run `node --test test/onboarding-docs.test.mjs` and watch it fail, make the document change, re-run, run `node scripts/feature.mjs check-frontmatter --feature 433`, review `git diff --cached`, commit with the given message (ending with the repository's co-author line), and `git push`. Never stage `dist/`. Tasks 2 and 3 both touch `test/onboarding-docs.test.mjs` and Task 3 depends on nothing from Task 2, but they share a file, so none is marked `[P]`.

## Decisions this plan settles

- **Assertion style.** The tests follow the file's existing style: regexes over `readFileSync`, matching short, load-bearing phrases. Stewards can reword the prose around them.
- **Creation flag.** `gh repo create` takes `--private` or `--public` (checked against `gh repo create --help`). The guide writes `--<recorded visibility>` and names both.
- **The setup record holds the visibility.** It's a required choice, so it appears in the setup record's required rows with no further change.
- **Which statements change.** A grep of the Markdown outside feature history finds the public claims at GOVERNANCE.md lines 25 and 31, README.md line 140, AGENTS.md line 46, and the setup guide's lines 18 and 42. `docs/relationships.md` line 136 and `.github/pull_request_template.md` line 9 overstate the readership and stay as they are (architect's call, Q1).

---

### Task 1: Visibility choice and private caveats in the setup guide (B1, B3)

**Test.** In `test/onboarding-docs.test.mjs`, change the first agents-start-here test's pattern list from:

```js
  for (const pattern of [/target owner\/name/i, /division namespace/i, /steward logins/i, /public repository/i]) assert.match(doc, pattern);
```

to:

```js
  for (const pattern of [/target owner\/name/i, /division namespace/i, /steward logins/i, /division visibility/i]) assert.match(doc, pattern);
```

Append at the end of the file:

```js
test('B1/B3: agents start here asks for public or private, recommends neither, and states the private caveats', () => {
  const doc = startHere();
  const row = doc.split('\n').find((line) => /^\|\s*Division visibility/i.test(line));
  assert.ok(row, 'a required-choice row for the division visibility');
  assert.match(row, /public or private/i);
  assert.doesNotMatch(row, /recommend/i);
  assert.match(doc, /visibility[^.]*never default/i);
  assert.match(doc, /paid GitHub plan/i);
  assert.match(doc, /merge policy isn.t enforced/i);
  assert.match(doc, /Pages site stays public/i);
  assert.match(doc, /--template jamiemitchellconsultants\/division-ontology --<recorded visibility> --clone/);
  assert.match(doc, /`--private`/);
  assert.doesNotMatch(doc, /public repository publishing source ontologies/i);
});
```

**Change** `docs/agents-start-here.md`:

1. Replace the row
   `| Confirmation that a public repository publishing source ontologies is intended | |`
   with
   `| Division visibility: public or private | |`
2. Replace the sentence
   `Never invent a target owner/name, a division namespace, or steward logins, and never default one of these four.`
   with
   `Never invent a target owner/name, a division namespace, steward logins or the division visibility, and never default one of these four. Offer public and private without recommending either.`
3. Directly after the "If any required answer is missing, stop and ask…" paragraph, add:

   ```markdown
   Before the founder chooses, state the private caveats:

   - Branch protection and required checks on a private repository need a paid GitHub plan (Pro, Team or Enterprise Cloud). Without one, the division's merge policy isn't enforced.
   - The division's published Pages site stays public unless the account can publish Pages privately.
   ```

4. In step 2, replace the command with:

   ````markdown
   ```bash
   gh repo create <target owner/name> --template jamiemitchellconsultants/division-ontology --<recorded visibility> --clone
   ```
   ````

   and add after the block: ``Use `--private` or `--public`, as recorded.``

**Commit:** `Ask for the division's visibility in agents start here`

---

### Task 2: Publication statements in GOVERNANCE.md and README.md (B8, Q1)

**Test.** Append:

```js
test('B8/Q1: GOVERNANCE and README word publication for any visibility', () => {
  for (const path of ['GOVERNANCE.md', 'README.md']) {
    const doc = text(path);
    assert.doesNotMatch(doc, /this repository is public/i, path);
    assert.match(doc, /everyone who can read this repository/i, path);
  }
  const governance = text('GOVERNANCE.md');
  assert.doesNotMatch(governance, /its review is public/i);
  assert.doesNotMatch(governance, /ontology becomes public/i);
  assert.match(governance, /which is everyone when the repository is public/i);
});
```

**Change** `GOVERNANCE.md`:

- Line 25: replace `Everything in the list and its review is public.` with `Everything in the list and its review is readable by everyone who can read this repository.`
- Line 31: replace
  `This repository is public, so the catalog publishes every concept and description of each registered or granted source. A private source may join only when its owner accepts that its ontology becomes public.`
  with
  `The catalog publishes every concept and description of each registered or granted source to everyone who can read this repository, which is everyone when the repository is public. A private source may join only when its owner accepts that its ontology becomes readable by everyone who can read this repository.`

**Change** `README.md` line 140: replace
`This repository is public, and the catalog includes every concept and description from each registered source. Registering a private repository publishes its ontology here, so register only sources whose ontology may be public.`
with
`The catalog includes every concept and description from each registered source, and everyone who can read this repository can read it. Registering a private repository makes its ontology readable by everyone who can read this repository, so register only sources whose owners accept that.`

**Commit:** `Word GOVERNANCE and README publication for any visibility`

---

### Task 3: Onboarding consent in AGENTS.md (B6, B8, Q1)

**Test.** Append:

```js
test('B6/B8/Q1: AGENTS checks the division visibility and asks for matching consent', () => {
  const doc = text('AGENTS.md');
  assert.doesNotMatch(doc, /this repository is public/i);
  assert.match(doc, /gh repo view [^\n]*--json visibility/);
  assert.match(doc, /everyone with read access to this repository/i);
  assert.match(doc, /everyone who can read this repository/i);
});
```

**Change** `AGENTS.md`, under "Short agent requests": replace the paragraph

`This repository is public. Registering or granting a source publishes all of its concepts and descriptions in `dist/`. Before onboarding a private repository, get its owner's confirmation that its ontology may be public, and stop if you don't have it.`

with

``Registering or granting a source publishes all of its concepts and descriptions in `dist/` to everyone who can read this repository. Before onboarding a private repository, check this repository's visibility with `gh repo view <this repository's owner/name> --json visibility`. If it is private, get the source owner's confirmation that its ontology may be read by everyone with read access to this repository; if it is public, get their confirmation that its ontology may be public. Stop if you don't have it.``

**Commit:** `Match onboarding consent to the division's visibility`

---

### Task 4: Full verification

1. `npm test`: every test passes, including the four changed or added in Tasks 1–3.
2. `grep -n -i "this repository is public" AGENTS.md GOVERNANCE.md README.md docs/agents-start-here.md` prints nothing.
3. `node scripts/feature.mjs check-frontmatter --feature 433` prints `frontmatter: ok`.

No commit. Report the three results in the increment handoff, then stop: this is the only increment, so the next step is the user phase (`feature-user`).
