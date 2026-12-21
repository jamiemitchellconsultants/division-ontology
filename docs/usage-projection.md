# Usage projection

`dist/usage.json` is the division's UsageProjection: for each source repository, the systems, components, dependencies, deployment resources and decisions that its own knowledge graph says it uses, with the evidence lines that support each fact. `npm run build` writes it with the catalog, `npm run check` fails when it is stale, and the scheduled sync proposes it in the same generated pull request as the catalog. Nobody edits it by hand.

It is written for tools that turn usage into catalog evidence. It is not the catalog: it never holds concept definitions, file content or line text, and the catalog files are the same with or without it.

## Format, version 1

The format is closed. A reader must refuse a file whose `schemaVersion` it does not know, or that has a field this page does not list. A new field or a changed meaning is a new version.

### Top level

| Field | Value |
| --- | --- |
| `schemaVersion` | `1`. |
| `division` | `{ "namespace": <the division namespace from division.json> }`. |
| `catalog` | `{ "sha256": <64 lowercase hex characters> }`, the SHA-256 of the exact bytes of `dist/catalog.json` from the same build. |
| `sources` | One entry for every source in the catalog, registered or granted, sorted by `id`. |

### Source entry

| Field | Value |
| --- | --- |
| `id` | `owner/name`, as in the catalog. |
| `origin` | `registered` or `granted`. |
| `url` | The registered URL, or `https://github.com/<id>` for a granted source. |
| `commit` | The full 40-character commit the catalog read. |
| `stale` | `true` only for a granted source whose catalog import is stale; its usage is carried from the previous projection. |
| `status` | The SourceUsageStatus: `available`, `unavailable`, `invalid` or `not-published`. |
| `reason` | `null` when `available`; otherwise one reason code from the table below. |
| `leftOut` | When `available`, the counts of assertions left out: `{ "inferred": n, "noUsageKind": n, "noCoveredEvidence": n }`. Otherwise `null`. |
| `nodes` | The graph nodes that the records name, sorted by `iri`. Empty unless `available`. |
| `records` | The usage records, sorted by `id`. Empty unless `available`. |

### Status and reason codes

| Status | Reason | Meaning |
| --- | --- | --- |
| `available` | `null` | Consent is given and the graph was read. `records` may still be empty. |
| `not-published` | `consent-absent` | The source has not consented. Its graph was not read. |
| `not-published` | `consent-invalid` | The consent setting is present but malformed. Its graph was not read. |
| `unavailable` | `graph-not-enabled` | Consent is given, but the source graph is not enabled at this commit. |
| `unavailable` | `graph-absent` | Consent is given, but the configured graph file does not exist at this commit. |
| `unavailable` | `source-not-readable` | The source is stale and no earlier usage for this commit could be carried. |
| `invalid` | `graph-invalid` | Consent is given, but the graph or its evidence failed validation. The build log has the loader's message. |

No reason carries free text.

### Node

`{ "iri", "label", "kind", "denotes", "designStatus" }`. `kind` is an Ontology Kit kind IRI. `denotes` is the linked concept IRI or `null`. `designStatus` is the node's design status IRI (decisions and behaviours carry one), otherwise `null`.

### Record

A UsageRecord is either an assertion or a decision.

- Assertion: `{ "type": "assertion", "id", "subject", "relationship", "object", "basis": "direct", "evidence" }`. Its subject or object has one of the division's usage kinds: by default `system`, `component`, `dependency`, `deployment-resource` and `decision` in `https://ontology-kit.dev/schema#`, or the kind IRIs listed in `usageKinds` in the division's `division.json`. The projection does not repeat the list; a reader that needs it reads `division.json` at the same division commit. Inferred assertions are never included, and decision records do not depend on the list.
- Decision: `{ "type": "decision", "id", "evidence" }`, for a decision node with its own evidence.

Every IRI a record names is in `nodes`, and every node is named by a record.

### Evidence

`{ "path", "startLine", "endLine", "blobId", "lineCount", "role" }`, sorted by path, start line, end line and role. `blobId` is the git blob id of the file at the source commit, and `lineCount` is the file's line count by the Ontology Kit's rule (newline characters, plus one when a non-empty file does not end in one), so a reader can check that the cited lines still exist. `role` is `implementation`, `test`, `selected-document`, `ontology` or `deployment`. Only evidence inside the source's configured coverage is cited. Evidence outside it is dropped, never a reason to treat the graph as invalid, even though the Ontology Kit's own checker refuses such a graph; an assertion left with none is counted in `noCoveredEvidence`, and the build log gives each source's count of dropped entries.

### Ordering and serialisation

Fields appear in the order listed. Text is compared by Unicode code point. The file is `JSON.stringify(value, null, 2)` followed by one newline, so the same inputs give the same bytes.

## Example

```json
{
  "schemaVersion": 1,
  "division": {
    "namespace": "https://example.org/division#"
  },
  "catalog": {
    "sha256": "0000000000000000000000000000000000000000000000000000000000000000"
  },
  "sources": [
    {
      "id": "example/booking",
      "origin": "registered",
      "url": "https://github.com/example/booking",
      "commit": "1111111111111111111111111111111111111111",
      "stale": false,
      "status": "available",
      "reason": null,
      "leftOut": {
        "inferred": 1,
        "noUsageKind": 0,
        "noCoveredEvidence": 0
      },
      "nodes": [
        {
          "iri": "https://example.org/booking/graph#api",
          "label": "Booking API",
          "kind": "https://ontology-kit.dev/schema#component",
          "denotes": null,
          "designStatus": null
        },
        {
          "iri": "https://example.org/booking/graph#postgres",
          "label": "PostgreSQL",
          "kind": "https://ontology-kit.dev/schema#dependency",
          "denotes": null,
          "designStatus": null
        }
      ],
      "records": [
        {
          "type": "assertion",
          "id": "https://example.org/booking/graph#api-uses-postgres",
          "subject": "https://example.org/booking/graph#api",
          "relationship": "https://ontology-kit.dev/schema#uses",
          "object": "https://example.org/booking/graph#postgres",
          "basis": "direct",
          "evidence": [
            {
              "path": "src/Api/Program.cs",
              "startLine": 12,
              "endLine": 14,
              "blobId": "2222222222222222222222222222222222222222",
              "lineCount": 40,
              "role": "implementation"
            }
          ]
        }
      ]
    },
    {
      "id": "example/payments",
      "origin": "granted",
      "url": "https://github.com/example/payments",
      "commit": "3333333333333333333333333333333333333333",
      "stale": false,
      "status": "not-published",
      "reason": "consent-absent",
      "leftOut": null,
      "nodes": [],
      "records": []
    }
  ]
}
```

## Consent

Usage is off by default, and a source that has not consented is listed `not-published` without its graph being read.

- **Registered source:** `"publishUsage": true` on its `sources.json` entry. Only the JSON value `true` counts. `false`, or no key, is `consent-absent`; any other value is `consent-invalid`. The change merges with current steward approval, after the source owner confirms that its usage evidence may be read by everyone who can read the division repository.
- **Granted source:** a file `.division-usage.json` at the repository root, holding a JSON object with `schemaVersion` 1 and a boolean `publishUsage`, in a regular file of at most 16 KiB. No steward approval is needed. A missing file, or `publishUsage: false`, is `consent-absent`. Content that does not give a clear yes or no, such as a `publishUsage` that is not a boolean or a `schemaVersion` other than 1, is `consent-invalid`. Keys the division does not use are named in the build log and do not change the answer. The file never affects the source's catalog import, and a division on an older template copy ignores it.
- **Scope:** without a `divisions` list, a granted source's consent covers every division the repository is granted to. With one, such as `"divisions": ["https://division.example/ontology#"]`, it covers only the divisions whose `division.json` namespace equals an entry exactly; elsewhere the source is `consent-absent`, its graph is not read, and the build log says the consent names other divisions. An empty list names no division.
- **Build log:** every consent problem, unused key and division mismatch is written to the build log with the source's id. None of it reaches the projection.
- **Withdrawal:** removing consent removes the source's records from the next projection. Earlier projections stay in each division's git history; withdrawing consent does not remove them.
- **Stale:** a granted source the catalog carries as stale keeps its last published usage unchanged, with `stale: true`. If there is none for the carried commit, it is `unavailable` with `source-not-readable`.

## Choosing usage kinds

Stewards can replace the default usage kinds by adding `usageKinds` to `division.json`, a non-empty list of distinct absolute kind IRIs:

```json
{
  "namespace": "https://division.example/ontology#",
  "stewards": ["steward-one"],
  "usageKinds": ["https://ontology-kit.dev/schema#component", "https://ontology-kit.dev/schema#source-symbol"]
}
```

The list applies to every source in the division, and `leftOut.noUsageKind` counts against it. A kind the Ontology Kit schema does not define is allowed, and the build log notes it once. A malformed list stops the build, because every build reads it. `division.json` is steward-governed, so the change merges only with current steward approval.

## Large sources

Git output is read with a 1 GiB buffer. For a source whose graph or evidence files are larger, set `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` to a whole number of MiB for `build` and `check`. Output beyond the buffer fails the build with a message naming the variable, rather than reporting the graph as invalid.

## Reading it

- Check `schemaVersion` first, and refuse anything other than `1`.
- Check `catalog.sha256` against the `dist/catalog.json` you read with it, so the two come from the same build.
- Treat every status other than `available` as "no usage known", never as "uses nothing". Show the reason code.
- Earlier projections are in git history; a reader that needs an older one reads `dist/usage.json` at that commit.
