---
feature: 441
slug: usage-projection
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Usage projection user guide

**Feature:** [#441](https://github.com/jamiemitchellconsultants/division-ontology/issues/441)

The usage projection, `dist/usage.json`, lists for each source repository the systems, components, dependencies, deployment resources and decisions its knowledge graph says it uses, with evidence that a reader can check line by line at the source's commit. It is published beside the catalog on every build, and a source appears with usage only when its owner has consented. The full contract is [docs/usage-projection.md](../../usage-projection.md); this guide says what each kind of user does with it.

## Readers and converter maintainers: read and trust the projection (B1–B10, B16, B17, B19, B20, B22, B23)

1. Pick a division commit and read the projection and the catalog at it:

   ```bash
   gh api -H 'Accept: application/vnd.github.raw+json' 'repos/<owner>/<repo>/contents/dist/usage.json?ref=<commit>'
   gh api -H 'Accept: application/vnd.github.raw+json' 'repos/<owner>/<repo>/contents/dist/catalog.json?ref=<commit>'
   ```

   Every division commit after this feature has a projection, even with no sources. The same commit always returns the same bytes.
2. Refuse any `schemaVersion` other than `1`. The format is closed: a field you do not know means a newer version.
3. Check that `catalog.sha256` is the SHA-256 of the `dist/catalog.json` bytes you read, and that `division.namespace` is the division you meant.
4. For each source, read `id`, `origin` (registered or granted), `url` and `commit`. The commit is the one the catalog records.
5. Read `status` and `reason` before anything else. Only `available` means the graph was read. Treat every other status as "no usage known", never as "uses nothing", and show the reason. `stale: true` means the source could not be read and its last published usage is carried unchanged.
6. Records are direct assertions only, each touching at least one usage kind, with the relationship IRI exactly as the source wrote it, plus decision records in every design status. Nodes carry IRI, label and kind. Nothing is inferred or renamed.
7. To verify a record, open each evidence path at the source's `commit`: the file's blob id and line count must match, and the line range must exist. Only evidence in areas the source graph marks covered is published.
8. `leftOut` counts what was not published, by reason (inferred, no usage kind, no covered evidence), so you can tell a small graph from a heavily filtered one.

The projection never carries concept definitions, file contents or line text.

## Source owners: consent, limit and withdraw (B11–B15, B24–B26)

Usage is off by default. Your graph is not read for the projection until you consent.

**Registered source.** Tell a steward, in writing, that your usage evidence (node labels, paths, line numbers, blob ids and line counts) may be read by everyone who can read the division repository. The steward opens a pull request adding `"publishUsage": true` to your `sources.json` entry, which merges with steward approval.

**Granted source.** Commit `.division-usage.json` at the root of your default branch:

```json
{ "schemaVersion": 1, "publishUsage": true }
```

No division change and no steward approval are needed. The next build in each division you are granted to publishes your usage. To limit it, add `"divisions": ["https://division.example/ontology#"]` with the namespaces that may publish it; other divisions list you as not published and do not read your graph. You may keep notes in other keys: the build names them in its log and still honours your answer.

**Check your answer.** Only an explicit `true` publishes. A value the build cannot read as a clear yes or no, such as `"publishUsage": "yes"`, lists you as `not-published` with `consent-invalid`, and the build log names you and the problem. The build never fails because of your consent.

**Withdraw.** Set `publishUsage` to `false` or remove it, or delete `.division-usage.json`. The next projection lists you with no records. Earlier projections stay in the division's git history.

**Where it goes.** The projection is committed only to the division repository, so exactly its readers can read it. It is not copied to the introduction page, workspaces or any other site.

## Stewards: govern and publish (B12, B18, B21, B27)

- **Review consent.** A `publishUsage` change to `sources.json` is steward-governed. Approve it only with the source owner's confirmation in the visibility terms above.
- **Choose usage kinds.** By default usage kinds are system, component, dependency, deployment resource and decision. Add `usageKinds` to `division.json` to replace them for every source; a kind the Ontology Kit does not define is allowed and noted in the build log.
- **Publish.** The sync's generated-only pull request carries the projection with the catalog and stays eligible for automatic merge. While the sync is disabled, refresh by hand as the [runbook](05-runbook.md) describes.
- **Keep it current.** `node src/cli.mjs check` fails when the committed projection is stale or does not match the format.
- **Read the build log.** It names every consent problem, unused consent key, consent for other divisions, dropped uncovered evidence and invalid graph, by source id. None of it reaches the projection.
- **Large sources.** Set `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` when a source's graph or evidence exceeds the 1 GiB git buffer.
