---
feature: 387
slug: relationship-master-list
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Relationship master list user guide

**Feature:** [#387](https://github.com/jamiemitchellconsultants/division-ontology/issues/387)

The relationship master list is the division's governed set of relationships that source graph claims may use. Each entry has a name, a stable IRI, a definition and an impact direction. The full contract is [docs/relationships.md](../../relationships.md); this guide says what each kind of user does with it.

## Consumers: read and pin the list (B1, B2, B3, B21, B22, B27)

1. Read [docs/relationships.md](../../relationships.md), starting at **For consumers**. It is the whole contract: location, format and versions, entries, IRIs, resolution, declarations and proposals.
2. Pick a commit of the division repository and read the list at it:

   ```bash
   gh api -H 'Accept: application/vnd.github.raw+json' 'repos/<owner>/<repo>/contents/relationships/master-list.json?ref=<commit>'
   ```

   The same commit always returns the same bytes. Not found means the division has no list at that commit, not an empty list.
3. Check `schemaVersion`. Version 1 is readable using only `schemaVersion` and each entry's `iri` and `impact`; other fields are optional to read.
4. For acceptance runs, read `relationships/test-list.json` the same way. Its `example-…` entries cover every impact direction, an alternative IRI, and retired entries with and without a replacement. None of them is in the real list, and the impact engine never uses them.

## Supplying repository owners: use names and propose new ones (B5, B6, B13, B14, B16)

**Use a relationship.** A claim's relationship matches an entry when it is the entry's IRI, one of its alternative IRIs (such as `kit:contains`), or, if your source declares it, your declared namespace followed by the entry's exact name. A name alone never matches, and matching is case-sensitive.

**Declare your names.** To write `<your namespace><name>` in your graph:

- a registered source asks a steward to add `"relationshipNames": [{"division": "<division namespace>", "namespace": "<your namespace>"}]` to its `sources.json` entry;
- a granted source commits `.division-relationships.json` at its repository root: `{"schemaVersion": 1, "relationshipNames": [{"division": "<division namespace>", "namespace": "<your namespace>"}]}`. No steward approval is needed.

Your namespace must be an HTTP IRI, and not the division's core namespace or another source's namespace. An invalid declaration is ignored and shows in impact results as `invalid-relationship-declaration`.

**Propose a relationship.** When no current entry fits:

1. Fork the division repository.
2. Add one entry to `relationships/master-list.json` with status `current`, a name of letters, digits, hyphen and underscore (starting with a letter, at most 64 characters), the IRI `<division namespace><name>`, a definition that says what kind of relationship it is and what distinguishes it, and an impact direction.
3. Run `node src/cli.mjs relationships check --base origin/main` in your fork. Fix every problem it lists.
4. Open a pull request against `main`. Fill in **Relationship proposal**: why no current entry fits, one example claim in general terms, and any near-match you considered. Everything in a fork and a pull request is public: never paste private evidence, and invent the example if you need to.
5. Follow the pull request. Open means pending; merged means accepted, with the entry listed from the merge commit; closed without merging means rejected, with the reason in a comment.

If your claim reads the other way round from an existing entry, use that entry with subject and object swapped; stewards decline inverses and synonyms.

## Division stewards: review, approve and retire (B7–B11, B15, B17–B19, B23, B26)

1. On a proposal, read the `merge-policy` check. It runs this repository's own validator on the proposal's lists, lists every problem in its summary, and then requires a current approval from a steward in `division.json`.
2. Review the meaning, using `GOVERNANCE.md`: one meaning per entry, a definition that does not just repeat the name, and no inverse or synonym of a current entry. Approve the current head, or request changes, or close it with the reason in a comment.
3. To retire an entry, set `"status": "retired"` and optionally `replacedBy` (a current entry's name) and `retirementReason`. Change nothing else. Retired entries stay in the list forever; their names and IRIs are never reused.
4. In place, you may only reword a definition and add alternative IRIs. To change a name, IRI or direction, retire the entry and add a new one.
5. The test list follows the same rules and the same approval.

The checks refuse, and name the entry and problem for: a missing field, a bad name, a duplicate name (ignoring case) or IRI, an IRI outside the division namespace or equal to a core term, an ambiguous alternative IRI, a definition equal to its name, a changed name, IRI or direction, a removed alternative IRI, a retired entry made current, a deleted entry, and a replacement that is missing or retired.

## Assessors: read impact results (B3, B20)

Impact paths follow each relationship's listed direction. The result names the list by catalog commit and SHA-256, and reports:

- `unlisted-relationship` for a relationship that matches no entry: its impact is unknown;
- `retired-relationship` for a retired entry that was still met: its direction is still followed, and the gap names the replacement if there is one;
- `invalid-relationship-declaration` for a source whose name declaration is invalid;
- `no-relationship-master-list` when the division has no list at the catalog commit.

## Division maintainers: start a division from the template (B24, B25, B26)

1. Follow [Agents start here](../../agents-start-here.md). Among the optional setup choices, **Start with an empty relationship list** is declined by default, which keeps the seven reviewed starter relationships.
2. `init-division` moves both lists into your namespace, and with `--empty-relationship-list` gives you a real list with no entries. The test list is kept either way.
3. Your own stewards in `division.json` and `.github/CODEOWNERS` govern your list from then on. Nothing here depends on any particular consuming tool, so you can change your list and its rules in your own reviewed pull requests.
