# Relationship master list

The division's relationship master list holds the relationships that source graph claims may use. Each one has a name, a stable IRI, a definition and an impact direction. Division stewards review every change to it.

## For consumers

A tool that reads the relationship list needs only this document. It covers:

- where the real list and the test list are, and how to pin each to a commit: [Location](#location);
- the file format and its versions: [Format and versions](#format-and-versions);
- how a relationship in a source graph is matched to an entry, and the two ways a source declares its relationship names: [Resolution](#resolution) and [Declaring relationship names](#declaring-relationship-names);
- what each status (`current` or `retired`) and each impact direction means: [Entries](#entries);
- how to propose a relationship and follow the proposal: [Proposing a relationship](#proposing-a-relationship).

This document is the contract. A division that moves its lists or changes these rules updates this document in the same pull request.

## Location

The division publishes two files:

- `relationships/master-list.json`, the real list;
- `relationships/test-list.json`, a small test list for consumers' acceptance runs. None of its names or IRIs appears in the real list.

Read either file at a commit through the GitHub contents API:

```text
GET /repos/<owner>/<repo>/contents/relationships/master-list.json?ref=<commit>
```

Pin the commit you read. The same path and commit always return the same bytes. A 404 means the division had no list at that commit, which is not the same as an empty list.

The files are authored and reviewed. They are not generated, and they never appear in `dist/catalog.json`.

## Format and versions

Each file is a JSON object:

```json
{
  "schemaVersion": 1,
  "relationships": [
    {
      "name": "contains",
      "iri": "<division namespace>contains",
      "definition": "…",
      "impact": "subject-to-object",
      "status": "current",
      "alternativeIris": ["https://ontology-kit.dev/schema#contains"]
    }
  ]
}
```

| Field | Required | Meaning |
| --- | --- | --- |
| `schemaVersion` | yes | The version of this format. |
| `relationships` | yes | Every entry, current and retired, in the order it was added. |
| `name` | yes | The relationship's name (see Entries). |
| `iri` | yes | The relationship's stable IRI (see IRIs). |
| `definition` | yes | One meaning: what kind of relationship it is and what distinguishes it. |
| `impact` | yes | Its impact direction (see Entries). |
| `status` | yes | `current` or `retired`. |
| `alternativeIris` | no | Other IRIs that stewards have reviewed as meaning exactly this relationship, such as the ontology kit's `kit:contains`. |
| `replacedBy` | no | Only on a retired entry: the name of the current entry that replaces it. |
| `retirementReason` | no | Only on a retired entry: why it was retired. |

The format version changes only when the format's shape does:

- adding an optional field that readers may ignore keeps the version;
- removing or renaming a field, or changing what a value means, raises the version, and this table records what changed.

| `schemaVersion` | Change |
| --- | --- |
| 1 | The first published format. A reader that relies only on `schemaVersion`, `iri` and `impact` reads every version 1 list. |

## Entries

A **name** starts with a letter, uses only letters, digits, hyphen and underscore, and is at most 64 characters. No two entries, current or retired, share a name ignoring case.

The **impact direction** is one of these four:

- `subject-to-object`: a change to the subject may affect the object;
- `object-to-subject`: a change to the object may affect the subject;
- `both`;
- `none`: a change on either side does not travel along this relationship. This is a reviewed decision, not a gap.

The **status** is `current` or `retired`. A retired entry stays in the list with its name, IRI, definition, direction and alternative IRIs unchanged. It may name a replacement and give a reason. New claims must not use a retired entry. Entries are never deleted, and a retired entry's name and IRI are never reused.

In place, only a definition's wording may change, and alternative IRIs may be added. A change of meaning or direction retires the entry and adds a new one with a new name and IRI.

## IRIs

An entry's IRI is the division's namespace, from `division.json`, followed by the entry's name. For example, `depends-on` in this repository is `https://github.com/jamiemitchellconsultants/division-ontology#depends-on`. An entry's IRI never changes, and it is never the IRI of a term in `core/ontology.ttl`.

## Resolution

The impact engine resolves a claim's relationship IRI to an entry in this order:

1. the IRI is the entry's IRI;
2. the IRI is one of the entry's alternative IRIs;
3. the claim's source has declared a namespace for this division's relationship names (see Declaring relationship names), and the IRI is that namespace followed by the entry's name.

Name matching is exact and case-sensitive: `Contains` does not resolve to `contains`. A matching name alone never resolves; the source must have declared the namespace. A relationship that resolves in none of these ways is unlisted, and the impact engine reports it as `unlisted-relationship`.

## Declaring relationship names

A source whose graph writes relationships as its own namespace followed by this division's names can declare that namespace. A declaration has this shape:

```json
"relationshipNames": [
  { "division": "<division namespace>", "namespace": "<the source's relationship namespace>" }
]
```

Each item names one division, at most once. The namespace must be an HTTP IRI, and it must not be the division's core namespace or another source's namespace.

- **Registered source:** the field goes on the source's entry in `sources.json`. Division stewards review it like any other source registration.
- **Granted source:** the owner alone declares it, in `.division-relationships.json` at the root of the source repository:

  ```json
  { "schemaVersion": 1, "relationshipNames": [ { "division": "<division namespace>", "namespace": "<N>" } ] }
  ```

  The file is read at the source commit that the catalog records. Divisions on older copies of the template ignore it.

An invalid declaration is ignored: none of that source's names resolve, and the impact engine reports one `invalid-relationship-declaration` gap for the source. Declarations never change the generated catalog.

## Proposing a relationship

When no current entry fits a claim, propose one:

1. Fork the division repository.
2. Add one entry to `relationships/master-list.json`, following Entries and IRIs above, with status `current`.
3. Open a pull request against the division's default branch, and fill in its "Relationship proposal" section: why no current entry fits, an example claim in general terms, and any near-match you considered.

The pull request and its fork are public. Never paste private evidence such as page text; an invented example is fine.

The list checks run on the pull request and report every problem. A division steward must approve the current head before it can merge. The pull request is the proposal's status:

- open: pending;
- merged: accepted, and the entry is listed from the merge commit;
- closed without merging: rejected. The steward gives the reason in a comment.

Stewards decline an inverse or a synonym of a current entry. Write the claim with subject and object swapped instead.
