---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 3. Save and open arrangements

Deliver B8, B9, B10, B12, B14 and B23, respecting Q1, Q3, Q5, Q6, Q7 and Q9. This increment adds the server side: migration `010_arrangements.sql`, journal events, the store, the opener and the routes. The deployable result: a reader saves a personal arrangement, gets its link, and anyone signed in can open it, drawn where it was saved.

## Fixtures

Extend `Scenario.AddTraversalSnapshot(kind)` in `runtime/RuntimeKnowledge.Tests/Scenario.cs` with these kinds:
- `arrangement`: a `hub` with 449 spokes `s0`–`s448` (`hub → sN`), plus cross edges `s0 → s1` and `s2 → hub`;
- `arrangement-same`: the same entities and edges with a new division commit, so it is a new snapshot id;
- `arrangement-grown`: `arrangement` plus a new entity `fresh` with `s0 → fresh`;
- `arrangement-shrunk`: `arrangement` without `s5`.

Activate them with the existing `ActivateTraversalAsync(kind)`. Positions in tests are `x = index * 10, y = 0`, with the focus `hub` at (0, 0).

## Task 8 — Contracts, migration and saving

- [ ] Add `runtime/RuntimeKnowledge.Tests/ArrangementStoreTests.cs` (`[Trait("Category", "Database")]`). Build the store from `scenario.Db`. Use `scenario.Actor` as the owner and `new Actor("https://issuer.test", "other")` as another reader.

```csharp
[Fact]
public async Task Create_appends_one_event_and_returns_every_position()           // B8
{
    await using var scenario = await Scenario.OpenAsync();
    await scenario.ActivateTraversalAsync("arrangement");
    var store = new ArrangementStore(scenario.Db);
    var draft = new ArrangementDraft("  Ordering view ", "personal", scenario.Hub, "outgoing",
        new ArrangementViewport(10, 20, 1.25), Positions(scenario, 450));
    var saved = await store.CreateAsync(scenario.Actor, canManage: false, draft, CancellationToken.None);
    var record = await store.GetAsync(scenario.Actor, false, saved.Id, CancellationToken.None);
    Assert.Equal(1, record!.Version);
    Assert.Equal("Ordering view", record.Name);
    Assert.Equal(450, record.Positions.Count);
    Assert.Equal(new ArrangementViewport(10, 20, 1.25), record.Viewport);
    Assert.Matches("^[0-9a-f]{64}$", await FingerprintColumn(scenario, saved.Id));
    Assert.Equal(1L, await EventCount(scenario, ArrangementStore.Saved));
    Assert.True(record.CanChange);
}
```

  Cover the remaining cases from the overview as separate facts:

  | Case | Expect |
  | --- | --- |
  | Name `""` or 101 characters | `invalidArrangement` |
  | Same personal name, owner, different case | `arrangementNameTaken` |
  | Same name, another owner | Saved |
  | Same name, same owner, `ReplaceExisting` | The old one is deleted and the new one saved, with two events |
  | Scope `shared`, `canManage: false` | `arrangementNotAllowed`, no event |
  | Direction `sideways`, or zoom ≤ 0 | `invalidArrangement` |
  | `SaveAsync` with version 1 | Version 2, positions replaced |
  | `SaveAsync` with version 1 again | `versionConflict`, row unchanged |
  | `SaveAsync` by `other` | `arrangementNotAllowed` |
  | `GetAsync` by `other` | Returned, `CanChange == false` |
  | Fingerprint `outgoing` over `{hub}` before and after a runtime relationship `hub → s0` is contributed | Different |
  | Fingerprint after an annotation on `hub` | Unchanged |
  | Fingerprint `incoming` over `{s1}` | Equal to sha256 of `p:<storage key of s0→s1>` |

- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter ArrangementStoreTests`. Expect missing types.
- [ ] Create the contracts in `runtime/RuntimeKnowledge.Contracts/Arrangements.cs`, and add `arrangementNotFound`, `arrangementNameTaken` and `arrangementNotAllowed` to `ProblemResponses.StatusFor` now (the store throws them). Create the migration as the overview lists. `positions` is `jsonb` of `[{ "key": PublishedKey, "x", "y" }]`. `changed_at` starts equal to `saved_at`. Grants follow `007`: `SELECT, INSERT, UPDATE` on both projections, and `SELECT, INSERT, UPDATE, DELETE` on `workspace_state.arrangement_views` for `workspace_api`.
- [ ] Implement `ArrangementStore` on the `AssessmentStore` pattern. `CreateAsync` validates the draft, locks the head, refuses `writesPaused`, checks the name with the partial-index predicate, computes the fingerprint with `ArrangementGraph.FingerprintAsync` over every position key, appends `arrangementSaved`, and applies it. `ApplyRecordedAsync` upserts the projection row from the payload.
- [ ] `ArrangementGraph.FingerprintAsync`: for each held key's storage form, read neighbours in the direction with `AgeGraph.NeighborsAsync` for the snapshot scope and for `runtime` (paging with `after` until fewer than 101 come back). Keep `p:<edge key>` for the snapshot scope, and `r:<edge key>` for runtime only when both endpoints resolve as available (`ContributionStore.ResolveEndpointAsync`, comparing the snapshot). Sort with ordinal comparison, deduplicate, join with `\n` and SHA-256 it. A helper query in SQL may replace the per-key loop if Task 14 shows it is too slow; the result must stay identical.
- [ ] Register `ArrangementStore` in `RuntimeKnowledge.Api/Program.cs`. Re-run, commit `feat: save graph arrangements as journal events` and push.

## Task 9 — Rename, delete and replay

- [ ] Add these facts to `ArrangementStoreTests`: renaming takes the version to 2 and keeps the id; renaming into a taken name is refused with `arrangementNameTaken`; deleting makes `GetAsync` return null, lets the name be reused, and is refused for `other`.
- [ ] In `ReplayTests.cs`: create, save, rename, delete one arrangement and create another, then rebuild. The rebuild report's `StateDigest` must equal one computed by `DigestAsync` on the live generation, and the rebuilt `arrangements` rows must equal the live ones column for column. A journal with a hand-inserted `arrangementDeleted` for an unknown id must fail the rebuild with `invalidJournal`.
- [ ] Implement `RenameAsync` and `DeleteAsync`. Rename re-appends `arrangementSaved` with the stored content and the new name. In `Replay.cs`, before the contribution fall-through, dispatch the four arrangement types to `ArrangementStore.ApplyRecordedAsync` with `ReadJson<ArrangementEvent>`. In `DigestAsync`, add ordered lines for `arrangements` (with `encode(sha256(positions::text::bytea), 'hex')`) and `arrangement_defaults`.
- [ ] Commit `feat: rename, delete and replay arrangements` and push.

## Task 10 — Open in pages

- [ ] Add `runtime/RuntimeKnowledge.Tests/ArrangementOpenTests.cs` (Database), using the `arrangement` fixture with all 450 entities held:

  | Case | Expect |
  | --- | --- |
  | Page through to the end | Pages of 200, 200 and 50 entities; page one's first entity is `hub`; the union equals the held set |
  | Collect every relationship across pages | Exactly the 451 fixture edges, each once |
  | Activate `arrangement-shrunk`, then open | `s5` is in `Unavailable` on its page and in no `Entities` |
  | Open page one, activate `arrangement-same`, request page two | `staleCursor` |
  | Open page one, `SaveAsync`, request page two | `staleCursor` |
  | Cursor `"x"` | `invalidCursor` |
  | Deleted id | null |

- [ ] Implement `OpenAsync` and the slice ordering in `ArrangementGraph`: sort `positions` by `(dx² + dy², key.StorageKey)` with ordinal comparison, where `dx` and `dy` are measured from the focus's saved position, then put the focus first. Resolve each key with `ContributionStore.ResolveEndpointAsync`. A key is unavailable when it doesn't resolve or its provenance snapshot differs from the active one. For relationships, add an `AgeGraph.EdgesAmongAsync(tx, graph, fromKeys, toKeys, scope, token)` helper using the Cypher in the overview. Build published steps through `ReadPublishedAsync`, and runtime steps through `ContributionStore.FindAsync` with the same availability rule as traversal. `Direction` on each step is `"outgoing"` relative to its `From`.
- [ ] Commit `feat: open an arrangement as a paged saved subgraph` and push.

## Task 11 — Arrangement routes

- [ ] Add `runtime/RuntimeKnowledge.Tests/ArrangementApiTests.cs` (Database, `ApiFixture.OpenAsync("Keycloak", ...)` with the `arrangement` fixture). Use `ClientWithToken(Read)` for two readers by giving the second a different `subject`; extend `ClientWithToken` with an optional `subject` parameter if it has none. Cover every row of the overview's Task 11 test list, asserting the status and the problem `code`.
- [ ] Add the OpenAPI checks: the generated document contains `/api/arrangements`, `/api/arrangements/{id}`, `/api/arrangements/{id}/rename`, `/api/arrangements/{id}/delete` and `/api/arrangements/{id}/open`, each tagged `Arrangements`. The existing spec-completeness tests in `RuntimeKnowledge.Tests/OpenApi` pass without new exemptions.
- [ ] Implement `ArrangementRoutes.MapArrangementRoutes`, following `AssessmentRoutes`. Use `Identity.GetActor(user)`, and `canManage` from the capability claim (make `Identity.Capability` internal). Add request examples to `OpenApiExamples` and link relations to API `WorkspaceLinks` (`arrangement`, `arrangement-open-next`). `POST /api/arrangements` returns `Results.Created($"/api/arrangements/{id:D}", saved)`. A null record returns `arrangementNotFound`. Map the routes in `Program.cs`.
- [ ] Run `dotnet build runtime/RuntimeKnowledge.Api` and commit `runtime/openapi/workspace-api.json` with the code. Commit `feat: add arrangement routes` and push.

## Task 12 — Open an arrangement in the explorer

- [ ] Add `runtime/RuntimeKnowledge.Tests/GraphExplorerArrangementTests.cs`. Use a handler that extends `GraphExplorerNavigationTests.ReadHandler`: route `POST api/arrangements/{id}/open` to a scripted list of pages, and `GET api/session` as today.

  | Setup and action | Observable result |
  | --- | --- |
  | Render `GraphExplorer` with `Id = <guid>`; pages 1 and 2 scripted | Two open requests, the second with page one's cursor; the heading is the focus's name |
  | Inspect the first `render` model | `held` has every record position keyed `n:<key>`; `view` equals the record viewport; `direction` select shows the record direction |
  | Page two answers 409 `staleCursor` | Status "These graph results have changed." and a **Reload** button; **Reload** requests page one again |
  | Open answers 404 | Text "This arrangement no longer exists." and a link to `./`; zero traversal requests |
  | After the last page | The scheduler starts; with a cap of 3 configured and 4 entities restored, the status says the size limit is reached |

- [ ] In `test/graph-explorer-renderer.test.mjs`: a new generation with `view: { centreX: 50, centreY: 60, zoom: 2 }` and a stubbed size sets the viewport so (50, 60) is centred at zoom 2, and doesn't call `fit`.
- [ ] Implement the client methods, `GraphExploration.MergeSaved`, `ArrangementSession` and the second route. Keep the read flow inside `Read`, adding a new `ReadKind.Arrangement`, so cancellation and error handling stay in one place. `MergeSaved` must call the same entity and edge registration as `Merge`, so revisions and arrivals stay consistent for `GraphDiagram.Changes`.
- [ ] Commit `feat: open an arrangement in the explorer` and push.

## Task 13 — Save, save as, rename, delete and copy link

- [ ] In `GraphExplorerArrangementTests`, cover each item in the overview's Task 13 test list. For the posted body, assert `positions.Count` equals the number of drawn nodes from the module's `modelPositions` fake, that held entries override model positions, and that `viewport` equals the `captureView` fake.
- [ ] Implement `ArrangementControls.razor` with parameters `ArrangementRecord? Open`, `bool CanManage` (unused until Task 17), `Func<Task<ArrangementDraftParts>> Capture` and the callbacks `OnSaved`, `OnRenamed` and `OnDeleted`. `ArrangementDraftParts(PublishedKey Focus, string Direction, ArrangementViewport View, IReadOnlyList<HeldPosition> Positions)` is built by `GraphExplorer`. Use `<dialog>` through a small JS interop (`showModal` and `close`) added to `graph-navigation-mark.js`. Write the clipboard with `navigator.clipboard.writeText`.
- [ ] Commit `feat: save and manage arrangements from the explorer` and push.

## Task 14 — Measure arrangement first view and fidelity

- [ ] Node tests: `checkFirstView([110,110,110,110,110],[100,100,100,100,100]).ok === true`; replacing the arrangement medians with 111 fails; fewer than five samples fails. `checkFidelity` passes at exactly 1 unit and 1% zoom, and fails just above either.
- [ ] In `fixture.mjs`, seed an arrangement through the API for the reference large fixture's entry entity, holding every node drawn at the expansion stop. In `run.mjs`, measure five automatic opens and five opens by link from navigation to `firstViewMs`, and check fidelity after the first page draws and after expansion stops, at 1280×800 and maximised.
- [ ] Commit `test: measure arrangement first view and fidelity` and push. This ends the increment: post the handoff and stop.
