# I3 — Bounded contribution reads

Delivers B8 and B10–B12 under Q1, Q4 and Q5. Use the [overview](../../superpowers/plans/bound-workspace-api-working-sets/plan.md) and the [architecture decisions](../../features/bound-workspace-api-working-sets/03-architecture.md#decisions). Keep migrations additive and deploy this increment only after the Web and API agree on the contract.

### Task 5 — Project contribution descriptors and revision parts

**Files** — Create `runtime/RuntimeKnowledge.Store/Sql/008_contribution_reads.sql`, `runtime/RuntimeKnowledge.Store/ContributionReadStore.cs`, `runtime/RuntimeKnowledge.Tests/ContributionReadStoreTests.cs`. Use `Contributions.cs` and `Replay.cs` as the existing authoritative write paths.

**Interfaces** — Add `ContributionCollectionKind` for annotations and codifications, `ContributionDescriptor(Guid Id, int Revision, string Kind, long WireBytes)` and `ContributionPart(int Ordinal, byte[] Bytes, long TotalBytes, string Sha256, int PartCount)` to the store. Expose `ReadDescriptorsAsync(NpgsqlTransaction tx, Guid generation, ContributionCollectionKind kind, PublishedKey owner, Guid? afterId, CancellationToken token)` returning up to 51 descriptors in contribution-ID order, and `ReadPartAsync(NpgsqlTransaction tx, Guid generation, Guid id, int revision, int ordinal, CancellationToken token)` returning one matching part or null.

- [ ] Add database tests using `Scenario.OpenAsync`, `ActivateAsync("initial")` and `ContributionStore.ApplyAsync`. Seed a version-1 annotation with at least 262,145 UTF-8 bytes and a codifying relationship with one association. Read all parts by ordinal, verify the digest (lowercase SHA-256 of the assembled UTF-8 JSON), and compare the complete record with `FindAsync`, including revision and provenance. Change text, then remove the contribution. The old revision's parts must become unavailable and a removed ID must leave the descriptor query. Run the same assertions for a backfill from legacy rows and a replay generation at the same journal prefix.

  ```csharp
  Assert.InRange(parts[0].Bytes.Length, 1, 256 * 1024);
  Assert.All(parts.SkipLast(1), part => Assert.Equal(256 * 1024, part.Bytes.Length));
  Assert.Equal(Enumerable.Range(0, parts.Count), parts.Select(part => part.Ordinal));
  Assert.Equal(descriptor.WireBytes, parts.Sum(part => (long)part.Bytes.Length));
  Assert.Equal(parts[0].Sha256, Convert.ToHexStringLower(SHA256.HashData(wire)));
  Assert.True(JsonNode.DeepEquals(JsonNode.Parse(wire),
      JsonSerializer.SerializeToNode(authoritative, WorkspaceJson.Options)));
  ```

- [ ] Run `bash deploy/workspace/database/test-db.sh run dotnet test runtime/RuntimeKnowledge.Tests --filter FullyQualifiedName~ContributionReadStoreTests`. Expect missing migration/read support.
- [ ] Add indexed length/digest metadata, a target-to-relationship lookup and indexed byte parts in PostgreSQL. Maintain them with the contribution projection write transaction by trigger, including old writers and replay. Use the authoritative JSON representation as UTF-8. Split records larger than 256 KiB and serve smaller rows in one bounded part. Remove stale parts on update or remove. Backfill from the authoritative rows idempotently with revision checks. Verify readiness against the selected generation before read cutover. Preserve journal and existing write results.
- [ ] Re-run the scoped tests. Include a backfill racing an edit and prove the replay generation reconstructs the same revision metadata and digest.
- [ ] Commit `feat(contributions): project indexed revision reads` and push.

### Task 6 — Account for the actual buffered envelope

**Files** — `runtime/RuntimeKnowledge.Api/ContributionResponseBudget.cs`, `runtime/RuntimeKnowledge.Api/LambdaHosting.cs`, `runtime/RuntimeKnowledge.Tests/ContributionResponseBudgetTests.cs`.

**Interfaces** — `ContributionResponseBudget.MaxBytes = 5 * 1024 * 1024`. `Fits(ReadOnlyMemory<byte> utf8Body, IReadOnlyDictionary<string, string> headers, int statusCode)` tests the same proxy representation and serializer used by Lambda dispatch. The writer admits a single candidate after reserving metadata and continuation bytes. Expose the actual final serialized byte count for qualification without recording the response body.

- [ ] Write exact boundary and escaping tests using the existing Lambda handler/proxy fixture. Construct payloads with quotes, backslashes, non-ASCII text, headers and cursor values. Vary synthetic padding to obtain actual envelopes equal to the budget and one byte over. Check that admission matches actual Lambda serialization and counts the escaped body, wrapper and headers.

  ```csharp
  Assert.Equal(5 * 1024 * 1024, ContributionResponseBudget.MaxBytes);
  Assert.Equal(ContributionResponseBudget.MaxBytes, atLimit.EnvelopeBytes);
  Assert.Equal(ContributionResponseBudget.MaxBytes + 1, overLimit.EnvelopeBytes);
  Assert.True(budget.Fits(atLimit.Utf8Body, atLimit.Headers, 200));
  Assert.False(budget.Fits(overLimit.Utf8Body, overLimit.Headers, 200));
  Assert.True(escaped.EnvelopeBytes > escaped.Utf8Body.Length);
  ```

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter FullyQualifiedName~ContributionResponseBudgetTests`. Expect the missing budget writer to fail.
- [ ] Use the existing ASP.NET JSON representation and Lambda proxy marshalling for byte accounting. Set headers before sizing, including route link headers, then freeze the variable metadata passed to the writer. Count with a capped buffer and stop after exceeding the remaining budget. Reuse the same calculation on the container path. Verify the final serialized envelope at the Lambda boundary for covered successful contribution results and emit only size, route class and correlation metadata for Q5.
- [ ] Re-run the scoped tests. Confirm decoded primary-body bytes alone would classify at least one test incorrectly.
- [ ] Commit `feat(contributions): budget serialized response bytes` and push.

### Task 7 — Connect bounded pages to detail and traversal

**Files** — `runtime/RuntimeKnowledge.Contracts/Contributions.cs`, `Api.cs`, `Published.cs`, `runtime/RuntimeKnowledge.Store/GraphQueries.cs`, new `runtime/RuntimeKnowledge.Api/ContributionReadRoutes.cs`, existing `WorkspaceRoutes.cs`, `WorkspaceOpenApi.cs` and `OpenApiExamples.cs`, Web `Services/WorkspaceClient.cs`, `Pages/Entity.razor`, `Components/GraphInspector.razor`, `TraversalPanel.razor`, `RelationshipStep.razor`, and `runtime/RuntimeKnowledge.Tests/ContributionPagingTests.cs`. Adapt the assertions that consume old inline collections in `WorkspaceScenarioTests.cs`, `ContributionTests.cs` and `TraversalPaginationAcceptanceTests.cs` to the new pages and owner keys.

**Interfaces** — A collection page contains `entries` and optional `nextCursor`. An entry contains a complete contribution or its compact `{ id, revision, kind, openToken }` reference. `POST /api/contributions/read/collection` consumes `{ kind, target, cursor }` and returns one collection page under the existing read policy. Keep the graph-level cursor and put annotation pages on distinct entities. Include one codifying contribution page keyed by published relationship for reuse by path steps.

- [ ] Add authenticated `ApiFixture` cases for detail, collection reader and graph. Seed 123 small annotations or codifications and check 50/50/23. Seed 123 annotations of 128 KiB and check a byte-limited prefix. Seed two distinct owners with 50 annotations of 70 KiB and repeat an owner on several paths. Under the shared envelope, force a deferred owner with zero initial entries and require a start cursor. Compare flattened IDs with the database's ascending ID order, verify once-only IDs and provenance, and confirm independent graph cursor progress. Parameter mismatch returns 422 before staleness is checked. Change a contribution and separately activate another snapshot to get 409. An anonymous/client-without-role request discloses no data.

  ```csharp
  Assert.Equal(new[] { 50, 50, 23 }, small.Pages.Select(page => page.Entries.Count));
  Assert.InRange(wide.Pages[0].Entries.Count, 1, 49);
  Assert.Equal(expectedIds, wide.Pages.SelectMany(page => page.Entries).Select(entry => entry.Id));
  Assert.Null(wide.Pages[^1].NextCursor);
  Assert.Empty(deferred.Entries);
  Assert.NotNull(deferred.NextCursor);
  Assert.Equal(expectedDeferredIds, recoveredDeferredIds);
  Assert.Equal(graphCursorBefore, graphCursorAfter);
  Assert.All(successfulEnvelopes, size => Assert.InRange(size, 1, 5 * 1024 * 1024));
  ```

- [ ] Run the database test launcher with `--filter FullyQualifiedName~ContributionPagingTests`. Expect the continuation and byte-bound cases to fail.
- [ ] Resolve unique owners in one repeatable-read view. Stage the base graph response, including endpoint metadata and owner cursor reservations, then allocate one budget across distinct entities in response order and codifications in first-path occurrence order. For each owner use the ordered prefix that fits, with 51-key lookahead and a maximum of 50 emitted entries. Bind the cursor to owner, kind, generation, snapshot, journal and last emitted ID or start position. Stop before a record that would fit on a fresh page but exceeds the remaining budget. Preserve traversal path order and cursor and scope attachments to U11. Update the Web to page the selected owners and handle stale cursors. Keep existing authorization and detail provenance.
- [ ] Re-run the scoped tests and previous contribution and traversal paging suites. Run `dotnet build runtime/RuntimeKnowledge.Api` to regenerate the spec, then run the OpenAPI suite.
- [ ] Commit `feat(contributions): page attachments within one response` and push.

### Task 8 — Open oversized revisions in the workspace

**Files** — `ContributionReadRoutes.cs`, API examples and spec, Web `Services/WorkspaceClient.cs` and `Components/ContributionRecordView.razor`, `runtime/RuntimeKnowledge.Tests/ContributionRecordReadTests.cs` and `ContributionRecordViewTests.cs`.

**Interfaces** — `POST /api/contributions/read/record` consumes `{ kind, target, id, revision, token }`. Return `{ ordinal, base64, totalBytes, sha256, nextToken }`, with no next token for the final part. The open token starts at ordinal zero. Each continuation binds collection, pinned generation/snapshot/journal, identity/revision and next ordinal.

- [ ] Seed an unchanged record whose serialized standalone response exceeds the envelope. Position a multibyte UTF-8 sequence across the first 256 KiB split. Confirm that the collection emits one reference for the ID and resumes independently. Fail the second read once, retry the same token, and reassemble the stored text, revision and provenance. For wrong owner, revision or ordinal expect 422 `invalidCursor`. With a formerly valid token after activation or edit expect 409 `staleCursor`; the viewer discards prior bytes and asks to reopen. Cover unauthenticated and no-role access on the first and later parts.

  ```csharp
  Assert.Equal(reference.Id, oversizedId);
  Assert.Equal(firstRecordOrdinal, 0);
  Assert.Equal(failedOrdinal, retriedOrdinal);
  Assert.Equal(totalBytes, reconstructed.LongLength);
  Assert.Equal(expectedDigest, Convert.ToHexStringLower(SHA256.HashData(reconstructed)));
  Assert.True(JsonNode.DeepEquals(expectedRecord, JsonNode.Parse(reconstructed)));
  Assert.All(tookEnvelopeBytes, bytes => Assert.InRange(bytes, 1, 5 * 1024 * 1024));
  ```

- [ ] Run the database test launcher for `ContributionRecordReadTests` and the non-database Web test for `ContributionRecordViewTests`. Expect the new record operation or viewer to be absent.
- [ ] Validate read policy, token shape and named record before view staleness, then verify live membership and ordinal bounds in one read transaction. Return one byte part with bounded Base64 encoding and successor token. Count the reference as one collection entry. Preserve resume state in the open view only, advance after a successful part, and decode across UTF-8 boundaries before verifying total bytes/digest and rendering the original record content.
- [ ] Re-run scope and Q4 access checks. Regenerate OpenAPI, including open and resume examples with synthetic values, and verify the committed spec.
- [ ] Commit `feat(contributions): resume oversized record reads` and push.

### Task 9 — Qualify contribution response envelopes

**Files** — `deploy/workspace/verify-working-set.mjs`, `deploy/workspace/verify-traversal-paging.mjs`, `test/workspace-working-set.test.mjs` and the Task 7/8 fixtures.

**Interfaces** — `validateContributionRun(record)` requires the four Q5 families and accepts only deployed evidence to certify Q5. Every successful sample provides marshalled envelope bytes, matched request ID, cursor progress and a parity digest. Keep only lengths and digests in the record.

- [ ] Test that missing oversized/resumed coverage and any envelope of `5 * 1024 ** 2 + 1` reject, while all required cases at exactly the budget pass. Include an HTTP-success record with missing final bytes, a non-final cursor that repeats, and local-only evidence.
- [ ] Run `node --test test/workspace-working-set.test.mjs`. Expect missing Q5 validation or an undetected over-limit sample.
- [ ] Add the Q5 cases from B10–B12, correlating actual Lambda envelope measurements with each detail, graph, continuation and record request. Include the two-owner and zero-prefix cases and record exact identity and parity counts. Preserve Q1 measurement at one and four concurrent requests. Use the same API/JSON contract in container smoke tests. Status remains pending for any environment not actually run.
- [ ] Re-run the Node tests and scoped graph/UI tests. Review the local response envelope result and the deployed evidence separately.
- [ ] Commit `test(contributions): qualify buffered response envelopes` and push. Run increment checks and stop after green CI and the I3 handoff.
