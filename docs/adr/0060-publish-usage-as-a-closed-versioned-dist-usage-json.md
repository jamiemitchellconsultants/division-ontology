---
status: accepted
date: 2026-12-20
feature: 441
---

# 0060 — Publish usage as a closed, versioned `dist/usage.json`

Feature: docs/features/usage-projection/

## Context

The UsageProjection is the one new contract between this repository and its first reader, the division evidence export in confluence-ontology-import (confluence-ontology-import#112). That reader converts each record into catalog extract facts, and the catalog's extract reader refuses any manifest whose paths lack content identity and line counts. So the projection must carry everything the converter needs without reading a source repository (B5, B6, B20), in a stable byte order (B17), in a closed format whose version changes with its shape (B19). Issue 39 decision 2 named the file `dist/usage.json`, with its own `schemaVersion: 1`, beside `dist/catalog.json` and leaving that file unchanged (Q5). The analyst deferred field names, ordering and documentation to this ADR (U15).

## Decision

The build writes `dist/usage.json`, documented in `docs/usage-projection.md` with one complete example. Version 1 has exactly the fields below, in this key order, and no others. Every field is always present; a value that does not apply is `null` or an empty array, never omitted.

```json
{
  "schemaVersion": 1,
  "division": { "namespace": "<division namespace from division.json>" },
  "catalog": { "sha256": "<64 lowercase hex: SHA-256 of the dist/catalog.json bytes this build wrote>" },
  "sources": [
    {
      "id": "<owner/name>",
      "origin": "registered | granted",
      "url": "<repository URL as configured; https://github.com/<id> for a granted source>",
      "commit": "<40 lowercase hex: the commit dist/catalog.json records for this source>",
      "stale": false,
      "status": "available | unavailable | invalid | not-published",
      "reason": "<reason code, or null when status is available>",
      "leftOut": { "inferred": 0, "noUsageKind": 0, "noCoveredEvidence": 0 },
      "nodes": [
        {
          "iri": "<node IRI>",
          "label": "<rdfs:label>",
          "kind": "<kind IRI, e.g. https://ontology-kit.dev/schema#component>",
          "denotes": "<concept IRI, or null>",
          "designStatus": "<design status IRI for a decision, or null>"
        }
      ],
      "records": [
        {
          "type": "assertion",
          "id": "<graph assertion IRI>",
          "subject": "<node IRI>",
          "relationship": "<relationship IRI exactly as the graph has it>",
          "object": "<node IRI>",
          "basis": "direct",
          "evidence": [
            {
              "path": "<repository-relative path>",
              "startLine": 1,
              "endLine": 1,
              "blobId": "<git blob id the graph records, verified against the file>",
              "lineCount": 1,
              "role": "implementation | test | selected-document | ontology | deployment"
            }
          ]
        },
        { "type": "decision", "id": "<decision node IRI>", "evidence": [] }
      ]
    }
  ]
}
```

- **Records.** An assertion record is a direct assertion whose subject or object has one of the division's usage kinds: by default `kit:system`, `kit:component`, `kit:dependency`, `kit:deployment-resource` and `kit:decision`, or the list the stewards give in `division.json` (B3, B8, B27; amended by ADR 0064). A decision record is a `kit:decision` node, with its own selected-document evidence, whatever its design status (B10). A decision record carries no subject, relationship, object or basis keys: `type` decides the shape, and both shapes are closed. Record ids are the graph's own IRIs, so they are stable across rebuilds of the same commit.
- **Nodes.** A source lists exactly the nodes its records name, once each, so a record refers to nodes by IRI and labels are not repeated.
- **Values.** Node, kind, relationship, concept and design-status values are IRIs exactly as the graph has them, which keeps later semantic matching possible (U13). `role` and `basis` are short tokens, because the loader already normalises the two graph schema versions' role IRIs.
- **Line count.** The number of LF bytes in the file at the commit, plus one when the file is non-empty and does not end in LF: the Ontology Kit's definition (`lineCount` in `templates/scripts/source-graph-git.mjs`), so a converter that counts the same file gets the same number.
- **Reason codes**, a closed set: `consent-absent` and `consent-invalid` (with `not-published`); `graph-not-enabled`, `graph-absent` and `source-not-readable` (with `unavailable`); `graph-invalid` (with `invalid`). No reason carries free text, so no file content can leak through an error message (B15). The build log prints the loader's full message for stewards.
- **leftOut** counts a readable graph's assertions that were left out, each under the first reason that applies, in the order inferred, no usage kind, no covered evidence (B9). It is `null` unless the status is `available`, or the source is stale and its carried entry had counts.
- **Order** (B17). Sources by `id`, nodes by `iri`, records by `id`, and evidence by `path`, then `startLine`, then `endLine`, then `role`, each compared by Unicode code point. Serialised as `JSON.stringify(value, null, 2)` plus a final newline, like `dist/catalog.json`.
- **Versioning** (B19). `schemaVersion` is an integer. Any change to the set of fields or to what a value means, adding a field included, makes a new version, recorded in `docs/usage-projection.md`. Readers refuse a version or a field they do not know.
- **Reading at a commit** (B20, U10). A reader pins a division commit, reads `dist/catalog.json` and `dist/usage.json` at it, and checks that the SHA-256 of the catalog bytes equals `catalog.sha256`. The projection never names the division commit, which cannot appear in its own commit; the reader records it, as issue 39 decision 6 has the converter do.

## Consequences

- The converter needs no access to source repositories: every citation it writes can be checked against the recorded commit, blob id and line count.
- A format change is a coordinated release with every reader. Additive changes are not free, because readers are closed.
- `noCoveredEvidence` counts assertions whose evidence all lies outside covered areas. The projector filters such evidence rather than refusing the graph (ADR 0064), so the count can be above zero.
- `dist/catalog.json`, `dist/catalog.md` and `dist/combined.nq` are unchanged (Q5).

## Alternatives considered

- **A usage section in `dist/catalog.json`.** Every existing reader, the workspace and C4 views included, would move to a new schema. Rejected in issue 39 decision 2.
- **Usage triples in `dist/combined.nq`.** The converter would need an RDF parser, and the work would wait on #197. Rejected in issue 39 decision 2.
- **Repeat each node inside every record.** Simpler to read one record alone, but a component cited by many assertions would repeat its label many times. A per-source node table keeps the file smaller at the cost of one lookup.
- **Short kind and relationship names.** Easier to read, but loses the IRIs that semantic matching needs, and two sources' local relationships could collide.
- **An open format that readers may extend.** Lets the division add fields without a coordinated release, but a reader could silently ignore something that changes meaning. Issue 39 decision 2 chose closed.
