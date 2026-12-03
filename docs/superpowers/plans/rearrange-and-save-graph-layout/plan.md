---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Rearrange and Save Graph Layout Implementation Plan

> **For agentic workers:** Use `superpowers:subagent-driven-development` (recommended) or `superpowers:executing-plans` to build this plan task by task after the plan PR is merged. Steps use checkbox syntax for tracking. Read the matching task in the detailed plan before writing its tests. Build one increment per session, and stop at each increment boundary.

**Goal** Let readers move graph entities and keep them where they put them, and save, share, find and reopen those arrangements. Arrangements survive graph changes, and the graph can fill the window.

**Architecture** Arrangements are workspace journal events with rebuildable projections (ADR 0049). A new open route returns an arrangement's saved entities in pages, nearest the focus first, with the relationships between them, and on the last page a relationship-fingerprint change flag (ADR 0050). In the browser, a layout memory keeps held positions for the life of the explorer page, across explorations (ADR 0051). Every way of moving a node goes through one hold call, and ADR 0047's placement goes around held nodes (ADR 0052).

**Tech stack** .NET 10.0.402 under `runtime/global.json`, ASP.NET Core minimal APIs, Npgsql with PostgreSQL, Apache AGE, Blazor WebAssembly, and Cytoscape.js 3.35.0 (pinned, unchanged). Tests use xUnit and bUnit, Node.js `node:test`, and the Playwright graph regression suite in `deploy/workspace/graph-regression/`.

**Spec** [Vision](../../../features/rearrange-and-save-graph-layout/01-vision.md) · [Behaviours B1–B30, Q1–Q9](../../../features/rearrange-and-save-graph-layout/02-behaviours.md) · [Architecture and ADRs 0049–0052](../../../features/rearrange-and-save-graph-layout/03-architecture.md). The increment names below link to the detailed plans.

## Increments

The workspace's sign-in, CI and deployment already serve the explorer, so no walking-skeleton increment is needed. Increments 1 and 2 are browser-only and ship first, because moving entities is useful before anything can be saved.

| Increment | Behaviour ids | Quality attributes to respect | Tasks |
| --- | --- | --- | --- |
| [1 — Move and hold](../../../detailed-implementations/rearrange-and-save-graph-layout/i1-move-and-hold.md) | B1, B2, B4, B5, B6 | Q3, Q4, Q5 | 1–5 |
| [2 — Maximise](../../../detailed-implementations/rearrange-and-save-graph-layout/i2-maximise.md) | B25, B26, B27 | Q5, Q8 | 6–7 |
| [3 — Save and open arrangements](../../../detailed-implementations/rearrange-and-save-graph-layout/i3-save-and-open.md) | B8, B9, B10, B12, B14, B23 | Q1, Q3, Q5, Q6, Q7, Q9 | 8–14 |
| [4 — Share and set defaults](../../../detailed-implementations/rearrange-and-save-graph-layout/i4-share-and-defaults.md) | B16, B17, B18, B19 | Q5, Q6, Q7 | 15–17 |
| [5 — Find views](../../../detailed-implementations/rearrange-and-save-graph-layout/i5-find-views.md) | B11, B13, B28 | Q1, Q5, Q6 | 18–20 |
| [6 — Changes since saving](../../../detailed-implementations/rearrange-and-save-graph-layout/i6-changes-since-saving.md) | B24, B30 | Q5, Q9 | 21–22 |
| [7 — Soon after (P2)](../../../detailed-implementations/rearrange-and-save-graph-layout/i7-soon-after.md) | B3, B7, B15, B20, B22, B29 | Q3, Q5 | 23–28 |

- Increments 1–6 hold every P1 behaviour, and increment 7 holds every P2 behaviour. There are no P3 behaviours.
- Shared arrangements and defaults (increment 4) come before the view picker (increment 5), because B13's open order needs defaults to exist before it can be tested end to end.
- Migration `010_arrangements.sql` creates every arrangement table in increment 3, including the reader view marks that B29 uses in increment 7. Once a migration is deployed it never changes, so later increments add no columns.
- Each `arrangementSaved` event records the viewport as a centre point and zoom, the snapshot id and the relationship fingerprint from increment 3 onwards. The event schema never changes later, so arrangements saved early still work with increment 6's change check.
- **Accepted gap between increments.** B14 and B28 replace unsaved positions after B15's warning. B15 is P2 and lands in increment 7, so until then opening another arrangement replaces unsaved positions without a warning (`feature-analyze` finding 5).

## Global constraints

- Work on `feature/rearrange-and-save-graph-layout/dev-build` once this plan's PR has merged and the build gate opens. Every task starts with its focused failing tests, and ends with its own commit and push.
- No new browser dependency. Cytoscape 3.35.0 stays pinned at `wwwroot/vendor/cytoscape/3.35.0/`. Do not add fcose or layout-utilities.
- Automatic placement and expansion never move a drawn node. Only the reader moves one, by drag, keyboard or **Move** (B2, Q3).
- Keyboard move step: **10** graph units with an arrow key, **50** with shift and an arrow key.
- A saved viewport is `{ centreX, centreY, zoom }` in graph coordinates. Restoring it puts that point at the centre of the view at that zoom, whatever the window size (Q9).
- Names are trimmed, **1–100** characters, and unique ignoring case: among one owner's personal arrangements, and separately among shared arrangements (B8, B16).
- Arrangement ids are random `Guid.NewGuid()` values. Never derive them from anything else (Q6).
- Scopes are exactly `personal` and `shared`. Directions are `both`, `incoming` and `outgoing`, as in #277.
- Journal event types are exactly `arrangementSaved`, `arrangementDeleted`, `arrangementDefaultMarked` and `arrangementDefaultCleared`, schema version 1.
- The relationship fingerprint is lowercase hex SHA-256 over the sorted, `\n`-joined identities of every relationship a held entity has in the arrangement's direction. Published relationships are `p:<edge storage key>` from the active snapshot, and runtime relationships are `r:<guid D>`, using the default unavailable-endpoint rule (runtime relationships with an unavailable endpoint are left out).
- Open pages hold up to **200** held entities, ordered by Euclidean distance from the focus's saved position, then by the key's storage form. The developer may lower 200 if a page exceeds the existing response byte budget (ADR 0042).
- Drag responsiveness: the longest gap between a drag movement and the next frame must be at most **200 ms** on the reference large fixture (Q4).
- Maximise fit: within **500 ms** of **Maximise**, **Restore** or the end of a resize, the graph area must be within **1 px** of its target size, and the centre point must have moved by at most **1 px** (Q8).
- First view of an arrangement: median of five runs, no more than **10%** slower than automatic placement of the same entity in the same run (Q1).
- Position fidelity: within **1** graph unit for positions and the centre point, and **1%** for zoom (Q9).
- New error codes and their statuses in `ProblemResponses.StatusFor`: `arrangementNotFound` → 404; `arrangementNameTaken` → 409; `arrangementNotAllowed` → 403; `invalidArrangement` → 422 (the default). Reuse `versionConflict`, `staleCursor`, `writesPaused` and `snapshotUnavailable`.
- Every new route declares its summary, the tag `Arrangements`, its success type, its workspace errors and a request example, as `AssessmentRoutes` does. Regenerate `runtime/openapi/workspace-api.json` with `dotnet build runtime/RuntimeKnowledge.Api` and commit it in the same task.
- Never touch ADRs 0045–0048, or any ADR outside 0049–0052.

## Review focus

1. **Two windows, one arrangement.** A reader saves in one window, then saves an older copy in another. The second save must be refused with `versionConflict` and must change nothing (Task 9, B20 in Task 26).
2. **A personal arrangement opened by someone else from its link.** It opens read-only. **Save**, rename and delete are refused on the server with `arrangementNotAllowed`, even when the request is sent by hand (Task 11).
3. **The snapshot changes partway through opening.** A cursor carrying an older snapshot is refused with `staleCursor`. The page marks the exploration out of date and offers **Reload**, as #277's B12 does, and never mixes pages from two snapshots (Tasks 10 and 12).
4. **A reader drags a node and then changes direction before the drag is reported.** The hold is recorded against the layout memory, not against the exploration, so the new exploration still draws the node where it was dropped (Tasks 2 and 3).
5. **Rebuild from the journal.** After replay, every arrangement, default and fingerprint must equal the live projections, and the replay digest must include them (Task 9).

---

## Increment 1 — Move and hold

### Task 1 — Layout memory

**Files** Create `runtime/RuntimeKnowledge.Web/Services/LayoutMemory.cs`. Test `runtime/RuntimeKnowledge.Tests/LayoutMemoryTests.cs`.

**Interfaces**
- Produces `sealed record HeldPoint(double X, double Y)`.
- Produces `sealed class LayoutMemory` with:
  - `IReadOnlyDictionary<PublishedKey, HeldPoint> Held`, `long Revision`;
  - `void Hold(IEnumerable<(PublishedKey Key, HeldPoint Point)> moves)`;
  - `void Replace(IEnumerable<(PublishedKey Key, HeldPoint Point)> positions)`;
  - `void Reset()`, `bool CanUndoReset`, `void UndoReset()` and `void ForgetUndo()`, used by Task 24 (B7), defined here so the memory owns its own history;
  - `event Action? Changed`.

- [ ] Write `LayoutMemoryTests`: holding adds or overwrites by key and bumps `Revision`; `Replace` drops keys it doesn't list; `Reset` empties `Held` and `UndoReset` restores exactly what was there; `ForgetUndo` clears the undo; a second `Reset` without an undo in between keeps the first snapshot.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter LayoutMemoryTests`. Expect a compile failure.
- [ ] Implement it. Don't register it in dependency injection, where scoped means one per app in WebAssembly. `GraphExplorer` creates its own instance, so each explorer page has its own memory.
- [ ] Re-run. Commit `feat: add layout memory for held graph positions` and push.

### Task 2 — Renderer holds and reports moves

**Files** Modify `runtime/RuntimeKnowledge.Web/wwwroot/graph-diagram.mjs`. Test `test/graph-explorer-renderer.test.mjs`.

**Interfaces**
- The render model gains `held: { [nodeId]: { x, y } }`. On a new generation it is the full map. Otherwise it holds only changes since the last render.
- The renderer places a pending node that has a held position at that position, marks its cell in the occupancy grid, and does not run `placeBeside` for it. A held node is never moved by placement.
- Produces the export `holdNode(state, id, x, y)` for the occupancy update. It frees the old cell only when no other drawn node sits in it, and takes the new one.
- `mount` sets `autoungrabify: false`. `dragfree` on a node calls `callbacks.moved([{ id, x, y }, ...])` for every node that moved in that gesture.
- Metrics gain `longestDragGapMs`, from `drag` events with the same input-to-frame method (Q4).

- [ ] Add node tests: a held node arrives at its held spot and its neighbours are placed around it; `placeBeside` never chooses a held node's cell; `holdNode` frees and takes cells correctly when two nodes shared a cell; a new generation with the same `held` map draws returning nodes at their held spots; `dragfree` reports `{ id, x, y }`; `snapshot().longestDragGapMs` records the gap.
- [ ] Run `node --test test/graph-explorer-renderer.test.mjs`. Expect failures.
- [ ] Implement it. Re-run. Commit `feat: draw held nodes where they were put and report drags` and push.

### Task 3 — Hold across explorations

**Files** Modify `Components/GraphDiagram.razor` and `Pages/GraphExplorer.razor`. Test `runtime/RuntimeKnowledge.Tests/GraphExplorerHoldTests.cs`.

**Interfaces**
- Consumes `LayoutMemory` (Task 1) and `moved` (Task 2).
- `GraphDiagram` gains `[Parameter] LayoutMemory Memory` and `[JSInvokable] Task NodesMoved(MovedNode[] moved)`, where `sealed record MovedNode(string Id, double X, double Y)`. Ids that aren't nodes are ignored.
- `DiagramModel` gains `Dictionary<string, GraphPoint> Held`. It sends everything on a new generation, and the keys whose position changed since the last send otherwise.
- `GraphExplorer` creates the memory once per page and never clears it on `ApplyPage`. On a restart whose focus is unchanged (direction, **Reload**, contribution save), it captures the viewport before and restores it after the first render, instead of fitting (B6).

- [ ] bUnit: after `NodesMoved`, the memory holds the key; a direction change re-renders a new generation whose first model carries that held point; **Reload** with an unchanged focus restores the captured viewport; **Back** after a reload still sends the held map; `Follow` leaves the memory unchanged (B5).
- [ ] Run, implement and re-run. Commit `feat: keep held positions across explorations` and push.

### Task 4 — Move without dragging

**Files** Modify `graph-diagram.mjs`, `GraphDiagram.razor`, `GraphExplorer.razor` and `Components/GraphInspector.razor`. Test `test/graph-explorer-renderer.test.mjs` and `runtime/RuntimeKnowledge.Tests/GraphExplorerHoldTests.cs`.

**Interfaces**
- JS: `diagram.moveBy(id, dx, dy)` and `diagram.armMove(id)`. The next background `tap` moves that node to the tapped graph position, and Escape cancels. Both go through `holdNode` and call `moved`.
- The diagram host gets `tabindex="0"`. Arrow keys move the inspected node by 10, or by 50 with shift (Global constraints), and are ignored when nothing is inspected.
- The inspector shows a **Move** button for a node. A polite status announces "Click where to put <label>" and then "Moved <label>" (Q5).

- [ ] Node tests: `moveBy` calls `moved` with the new spot; `armMove` then a background tap places the node at the event's graph position; Escape disarms it.
- [ ] bUnit: arrow and shift-arrow on the host invoke `moveBy` with ±10 and ±50; **Move** arms the node and shows the status; the moved node is held.
- [ ] Implement. Commit `feat: move a node by keyboard or by Move and click` and push.

### Task 5 — Measure held stability and drag responsiveness

**Files** Modify `deploy/workspace/graph-regression/measure.mjs`, `measure-run.mjs` and `run.mjs`. Test `test/graph-measure.test.mjs`.

**Interfaces**
- Produces `checkHeld(before, after)`, which returns `{ ok, moved: [...ids] }` and fails when any id is more than 1 graph unit from where it was.
- Produces `checkDragGap(ms)`, which passes when the gap is at most 200 ms (Q4).
- The run drags three nodes on the reference large fixture while expansion runs to the cap. It then follows, goes **Back**, changes direction and reloads, and records held positions around each step (Q3).

- [ ] Node tests for both checks at, just below and just above their limits.
- [ ] Implement. Run `npm test`. Commit `test: measure held stability and drag gaps` and push.

## Increment 2 — Maximise

### Task 6 — Resize keeping the centre

**Files** Modify `graph-diagram.mjs`. Test `test/graph-explorer-renderer.test.mjs`.

**Interfaces**
- Produces `keepCentre(cy, change)`. It reads the graph point at the centre, runs `change()`, calls `cy.resize()` and pans so that point is back at the centre, keeping the zoom.
- `mount` adds a `ResizeObserver` on the host that calls `keepCentre` with a no-op change, and disconnects it on `dispose`.
- Produces `diagram.captureView()`, which returns `{ centreX, centreY, zoom }`, and `diagram.restoreView(view)`. Both are used by increment 3.

- [ ] Node tests with a fake `cy`: after a resize, the centre point is unchanged within 1 unit and the zoom is unchanged; a `restoreView` of a view captured at another size puts the same point at the centre.
- [ ] Implement. Commit `feat: keep the graph centre when its area resizes` and push.

### Task 7 — Maximise frame

**Files** Modify `GraphExplorer.razor` and `wwwroot/workspace.css`. Modify `measure.mjs` and `run.mjs` for Q8. Test `runtime/RuntimeKnowledge.Tests/GraphExplorerMaximiseTests.cs` and `test/graph-measure.test.mjs`.

**Interfaces**
- The explorer's content is wrapped in `<div class="graph-explorer" data-graph-maximised="true|false">`. `.graph-explorer[data-graph-maximised=true]` is `position: fixed; inset: 0; overflow: auto`, with an explicit background from the existing tokens. Its `.graph-diagram` grows to the remaining height.
- The toolbar shows **Maximise**, which turns into **Restore** while maximised. Escape restores only when no inspector form, dialog or menu inside the explorer has focus. Restoring returns keyboard focus to **Maximise** and the page scroll to where it was (captured with `window.scrollY` through JS interop).
- The state isn't persisted, so each visit starts normal (B27).
- Produces `checkFit(sample)`, which passes when the size is within 1 px and the centre moved by at most 1 px within 500 ms (Q8).

- [ ] bUnit: **Maximise** toggles the attribute and the label; Escape restores; Escape with the inspector's editor open doesn't restore; focus returns to **Maximise**; a new page render starts normal.
- [ ] Node tests for `checkFit`. The regression run maximises, resizes to a phone width (375×812) and restores, recording each sample.
- [ ] Implement. Commit `feat: let the graph fill the window` and push.

## Increment 3 — Save and open arrangements

### Task 8 — Contracts, migration and saving

**Files** Create `runtime/RuntimeKnowledge.Contracts/Arrangements.cs`, `runtime/RuntimeKnowledge.Store/Sql/010_arrangements.sql`, `runtime/RuntimeKnowledge.Store/Arrangements.cs` and `runtime/RuntimeKnowledge.Store/ArrangementGraph.cs`. Test `runtime/RuntimeKnowledge.Tests/ArrangementStoreTests.cs` (`[Trait("Category", "Database")]`).

**Interfaces** (Contracts; JSON camelCase through `WorkspaceJson`)
- `ArrangementViewport(double CentreX, double CentreY, double Zoom)`
- `HeldPosition(PublishedKey Key, double X, double Y)`
- `ArrangementDraft(string Name, string Scope, PublishedKey Focus, string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, bool ReplaceExisting = false)`. With `ReplaceExisting`, a same-name arrangement the caller may change is deleted in the same transaction.
- `ArrangementChanges(int ExpectedVersion, PublishedKey Focus, string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions)`
- `ArrangementRecord(Guid Id, int Version, string Name, string Scope, Actor Owner, PublishedKey Focus, string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, string SnapshotId, Actor CreatedBy, Actor LastSavedBy, DateTimeOffset SavedAt, bool IsDefault, bool CanChange)`
- `ArrangementSaved(Guid Id, int Version, long Position)`

The Store produces `sealed class ArrangementStore(Db db, TimeProvider? clock = null)`:
- `const string Saved = "arrangementSaved"`, `Deleted = "arrangementDeleted"`, `DefaultMarked = "arrangementDefaultMarked"`, `DefaultCleared = "arrangementDefaultCleared"`;
- `Task<ArrangementSaved> CreateAsync(Actor actor, bool canManage, ArrangementDraft draft, CancellationToken token)`;
- `Task<ArrangementSaved> SaveAsync(Actor actor, bool canManage, Guid id, ArrangementChanges changes, CancellationToken token)`;
- `Task<ArrangementRecord?> GetAsync(Actor viewer, bool canManage, Guid id, CancellationToken token)`;
- `internal static Task ApplyRecordedAsync(NpgsqlTransaction tx, ProjectionState state, string type, Guid id, int version, Actor actor, DateTimeOffset at, string snapshotId, ArrangementEvent payload, CancellationToken token)`.

It also produces `internal static class ArrangementGraph` with `Task<string> FingerprintAsync(NpgsqlTransaction tx, ProjectionState state, IReadOnlyCollection<PublishedKey> keys, string direction, CancellationToken token)`.

`ArrangementEvent(Guid ArrangementId, int Version, string? Name, string? Scope, Actor? Owner, PublishedKey? Focus, string? Direction, ArrangementViewport? Viewport, IReadOnlyList<HeldPosition>? Positions, string? Fingerprint)` carries everything for `arrangementSaved`, and only the id and version for `arrangementDeleted`.

The migration creates:
- `workspace_projection.arrangements (generation, arrangement_id, version, name, scope, owner_issuer, owner_subject, focus_key, direction, centre_x, centre_y, zoom, positions jsonb, snapshot_id, fingerprint, created_by_issuer, created_by_subject, saved_by_issuer, saved_by_subject, saved_at, changed_at, deleted)`;
- unique partial indexes on `(generation, owner_issuer, owner_subject, lower(name)) WHERE scope = 'personal' AND NOT deleted` and `(generation, lower(name)) WHERE scope = 'shared' AND NOT deleted`;
- `workspace_projection.arrangement_defaults (generation, focus_key, arrangement_id, PRIMARY KEY (generation, focus_key))`;
- `workspace_state.arrangement_views (reader_issuer, reader_subject, arrangement_id, seen_at, PRIMARY KEY (reader_issuer, reader_subject, arrangement_id))`, outside the rebuildable projections, with the same grants pattern as `007_assessments.sql`.

- [ ] Write `ArrangementStoreTests`:
  - creating a personal arrangement appends one `arrangementSaved` event at version 1 and returns a record with every held position, the centre and zoom, the active snapshot and a 64-hex fingerprint;
  - names are trimmed; an empty name or one over 100 characters is refused with `invalidArrangement`;
  - a duplicate personal name for the same owner, ignoring case, is refused with `arrangementNameTaken`, but the same name for another owner is allowed;
  - the same duplicate with `ReplaceExisting` deletes the old arrangement and saves the new one in one transaction;
  - a `shared` scope without `canManage` is refused with `arrangementNotAllowed`;
  - a save with the right expected version bumps the version and replaces the positions;
  - a stale expected version is refused with `versionConflict` and leaves the row unchanged;
  - a save by a non-owner of a personal arrangement is refused with `arrangementNotAllowed`;
  - `GetAsync` by any reader returns a personal arrangement with `CanChange = false` for non-owners;
  - the fingerprint for `outgoing` covers only edges leaving held keys;
  - adding a runtime relationship from a held entity to a new entity changes the fingerprint, while an annotation doesn't.
- [ ] Run `dotnet test runtime/RuntimeKnowledge.Tests --filter ArrangementStoreTests`. Expect compile failures.
- [ ] Implement it following `AssessmentStore`: `LockHeadAsync`, `ReadWritableAsync`, `AppendAsync` and the apply method in one transaction, with microsecond-truncated time. Register the store in `Program.cs`.
- [ ] Re-run. Commit `feat: save graph arrangements as journal events` and push.

### Task 9 — Rename, delete and replay

**Files** Modify `Store/Arrangements.cs` and `Store/Replay.cs`. Test `ArrangementStoreTests.cs` and `ReplayTests.cs`.

**Interfaces**
- `Task<ArrangementSaved> RenameAsync(Actor actor, bool canManage, Guid id, int expectedVersion, string name, CancellationToken token)` appends `arrangementSaved` with the unchanged content and the new name.
- `Task DeleteAsync(Actor actor, bool canManage, Guid id, int expectedVersion, CancellationToken token)` appends `arrangementDeleted`, sets `deleted`, and removes any `arrangement_defaults` row for it in the same transaction.
- Replay dispatches the four event types to `ArrangementStore.ApplyRecordedAsync`. The digest adds lines for `arrangements` (id, version, name, scope, focus key, direction, centre, zoom, sha256 of positions, fingerprint, deleted) and for `arrangement_defaults`.

- [ ] Tests: renaming keeps the id and the link and takes the version to 2; renaming into a taken name is refused; deleting makes `GetAsync` return null and frees the name; a rebuild after create, save, rename and delete gives the same digest as the live state; a replayed `arrangementDeleted` for an unknown id fails the rebuild with `invalidJournal`.
- [ ] Implement. Commit `feat: rename, delete and replay arrangements` and push.

### Task 10 — Open in pages

**Files** Modify `Store/ArrangementGraph.cs` and `Store/Arrangements.cs`. Test `runtime/RuntimeKnowledge.Tests/ArrangementOpenTests.cs` (Database).

**Interfaces**
- Contracts: `ArrangementOpenPage(string SnapshotId, ArrangementRecord? Arrangement, IReadOnlyList<TraversalEntity> Entities, IReadOnlyList<TraversalStep> Relationships, IReadOnlyList<PublishedKey> Unavailable, string? NextCursor)`. Increment 5 adds `Views` and `Chosen`, and increment 6 adds `Change`, as nullable properties at the end of the record.
- `Task<ArrangementOpenPage?> OpenAsync(Actor viewer, bool canManage, Guid id, string? cursor, CancellationToken token)` returns null for an unknown or deleted id.
- Pages follow the order in Global constraints, and the focus is always the first entity on page one. Each page returns the available entities in its slice (resolved as traversal resolves them), the relationships between that slice and itself or earlier slices (as `TraversalStep`s built exactly as `GraphQueries.TraverseAsync` builds them), and the keys in the slice that are no longer available.
- The cursor is base64url JSON `{ v: 1, id, version, page, snapshot }`. A different active snapshot or arrangement version gives `staleCursor`, and a malformed cursor gives `invalidCursor`.

- [ ] Tests: with 450 held entities, the pages hold 200, 200 and 50; page one starts with the focus; every relationship between held entities appears exactly once across the pages; an entity removed from the snapshot appears in `Unavailable` and not in `Entities`; a cursor after a new activation gives `staleCursor`; a cursor after a save gives `staleCursor`.
- [ ] Implement it with Cypher `MATCH (a:Entity)-[r:Relationship]->(b:Entity) WHERE a.key IN $from AND b.key IN $to AND (r.scope = $scope OR r.scope = 'runtime')`, called once for slice×earlier and once for earlier×slice, plus slice×slice.
- [ ] Commit `feat: open an arrangement as a paged saved subgraph` and push.

### Task 11 — Arrangement routes

**Files** Create `runtime/RuntimeKnowledge.Api/ArrangementRoutes.cs`. Modify `Program.cs`, `ProblemResponses.cs`, `OpenApiExamples.cs`, `WorkspaceLinks.cs` (API) and `runtime/openapi/workspace-api.json`. Test `runtime/RuntimeKnowledge.Tests/ArrangementApiTests.cs` (Database).

**Interfaces** (every route requires `Identity.ReadPolicy`; `canManage` is `user.HasClaim(Identity.Capability, "manage")`, exposing `Capability` as `internal` if it isn't already)

| Method and path | Body | Success |
| --- | --- | --- |
| `POST /api/arrangements` | `ArrangementDraft` | 201 `ArrangementSaved` |
| `GET /api/arrangements/{id}` | | 200 `ArrangementRecord` |
| `PUT /api/arrangements/{id}` | `ArrangementChanges` | 200 `ArrangementSaved` |
| `POST /api/arrangements/{id}/rename` | `RenameArrangementRequest(int ExpectedVersion, string Name)` | 200 `ArrangementSaved` |
| `POST /api/arrangements/{id}/delete` | `DeleteArrangementRequest(int ExpectedVersion)` | 204 |
| `POST /api/arrangements/{id}/open` | `OpenArrangementRequest(string? Cursor)` | 200 `ArrangementOpenPage` |

- [ ] API tests:
  - a reader creates and reads their own arrangement;
  - a second reader reads it by id with `canChange` false, and their PUT, rename and delete are 403 `arrangementNotAllowed` (Review focus 2);
  - a manager is also 403 on someone else's personal arrangement;
  - no role gives 403 with no row written;
  - an unknown id is 404 `arrangementNotFound`;
  - a stale version is 409 `versionConflict`;
  - a duplicate name is 409 `arrangementNameTaken`;
  - the OpenAPI document contains every route with the tag `Arrangements`, and the committed spec matches the build.
- [ ] Implement. Run `dotnet build runtime/RuntimeKnowledge.Api` and commit the regenerated spec. Commit `feat: add arrangement routes` and push.

### Task 12 — Open an arrangement in the explorer

**Files** Modify `Services/WorkspaceClient.cs`, `Services/GraphExploration.cs`, `Components/GraphDiagram.razor`, `wwwroot/graph-diagram.mjs` and `Pages/GraphExplorer.razor`. Create `Services/ArrangementSession.cs`. Test `runtime/RuntimeKnowledge.Tests/GraphExplorerArrangementTests.cs`.

**Interfaces**
- The client gains `CreateArrangement`, `GetArrangement`, `SaveArrangement`, `RenameArrangement`, `DeleteArrangement` and `OpenArrangement(Guid id, string? cursor, CancellationToken)`, which map one-to-one to Task 11.
- `GraphExploration.MergeSaved(ArrangementOpenPage page)` returns `MergeResult`. It adds entities as `Unexpanded` and relationships as edges with #277's edge ids, and returns `SnapshotChanged` on a snapshot mismatch.
- `ArrangementSession` exposes `ArrangementRecord? Open` and `void Opened(ArrangementRecord record)`.
- `DiagramModel` gains `ArrangementViewport? View`. On a new generation with a view, the renderer applies `restoreView` instead of fitting.
- `GraphExplorer` gains the route `@page "/graph/arrangement/{Id:guid}"`. Opening reads page one, replaces the layout memory with the record's positions, starts an exploration at the record's focus and direction, renders with the view, then fetches later pages and merges each one. A `staleCursor` marks the exploration out of date and offers **Reload**, which opens the arrangement again (Review focus 3). After the last page, `scheduler.Start` runs as in #277. A 404 shows "This arrangement no longer exists." with a link to search (B12).

- [ ] bUnit with a fake API: opening by id requests page one then page two; nodes are rendered with held positions and the view; the focus heading shows the record's focus; a stale cursor shows **Reload**; a 404 shows the message and the search link, with no traversal request; the restored entities count towards the scheduler's cap.
- [ ] Implement. Commit `feat: open an arrangement in the explorer` and push.

### Task 13 — Save, save as, rename, delete and copy link

**Files** Create `Components/ArrangementControls.razor`. Modify `GraphExplorer.razor` and `GraphDiagram.razor` (adding `CaptureViewAsync()`). Test `GraphExplorerArrangementTests.cs`.

**Interfaces**
- The toolbar shows **Save as** always; **Save**, **Rename** and **Delete** only when the open arrangement's `canChange` is true; and **Copy link** when an arrangement is open. The name dialog is a native `<dialog>` with a text input and a status line.
- Saving sends every drawn entity's current position, from `diagram.modelPositions()` merged with the layout memory, and `captureView()`.
- An `arrangementNameTaken` response offers **Pick another name** or **Replace**. **Replace** sends the draft again with `ReplaceExisting = true` (B8).
- **Copy link** writes `<base>graph/arrangement/<id>` to the clipboard through JS interop, and announces "Link copied".
- After a delete, the view stays as it is and the arrangement is no longer open (B10).

- [ ] bUnit: **Save as** posts the positions of every drawn node and the view; **Save** sends the expected version; a non-owner sees no **Save**, **Rename** or **Delete**; a name clash shows both options; **Replace** resends with `ReplaceExisting`; a delete keeps the nodes rendered; **Copy link** writes the right URL; save results are announced politely (Q5).
- [ ] Implement. Commit `feat: save and manage arrangements from the explorer` and push.

### Task 14 — Measure arrangement first view and fidelity

**Files** Modify `deploy/workspace/graph-regression/measure.mjs`, `run.mjs` and `fixture.mjs`. Test `test/graph-measure.test.mjs`.

**Interfaces**
- Produces `checkFirstView(arrangementMs[], automaticMs[])`, which passes when median(arrangement) ≤ 1.10 × median(automatic), with five samples each (Q1).
- Produces `checkFidelity(saved, drawn, savedView, drawnView)`: positions and centre within 1 unit, zoom within 1% (Q9).
- The run saves an arrangement on the reference large fixture, then reopens it five times by link at 1280×800 and once maximised. Each time it compares against five automatic opens of the same entity, and checks fidelity after opening and after expansion stops.

- [ ] Node tests for both checks at their limits. Implement. Commit `test: measure arrangement first view and fidelity` and push.

## Increment 4 — Share and set defaults

### Task 15 — Shared arrangements and defaults in the store

**Files** Modify `Store/Arrangements.cs` and `Store/Replay.cs`. Test `ArrangementStoreTests.cs` and `ReplayTests.cs`.

**Interfaces**
- `CreateAsync` with scope `shared` requires `canManage`. Shared names are unique among shared arrangements.
- Any `canManage` actor may save, rename or delete any shared arrangement. Owners may change only their personal ones.
- `Task MarkDefaultAsync(Actor actor, bool canManage, Guid id, int expectedVersion, CancellationToken token)` and `Task ClearDefaultAsync(Actor actor, bool canManage, PublishedKey focus, CancellationToken token)` append `arrangementDefaultMarked` and `arrangementDefaultCleared`. Marking a personal arrangement is refused with `invalidArrangement`.
- Marking or clearing sets `changed_at` on the affected arrangements (Task 28 uses it).
- A save that changes a default arrangement's focus appends `arrangementDefaultCleared` for the old focus in the same transaction (B18). Deleting a default also clears it (B17).
- `ArrangementRecord.IsDefault` reflects `arrangement_defaults`.

- [ ] Tests: a manager shares an arrangement, and a reader's attempt is refused; a second manager can save, rename and delete the first manager's shared arrangement; marking B as default replaces A as default and A stays shared; clearing removes the default; a refocusing save clears the old default; deleting a default clears it; replay reproduces the defaults.
- [ ] Implement. Commit `feat: share arrangements and mark defaults` and push.

### Task 16 — Default routes and permission checks

**Files** Modify `ArrangementRoutes.cs`, `OpenApiExamples.cs` and `runtime/openapi/workspace-api.json`. Test `ArrangementApiTests.cs`.

**Interfaces**
- `POST /api/arrangements/{id}/default` with `MarkDefaultRequest(int ExpectedVersion)` returns 204, under `Identity.ManagePolicy`.
- `POST /api/arrangements/defaults/clear` with `ClearDefaultRequest(PublishedKey Focus)` returns 204, under `Identity.ManagePolicy`.

- [ ] API tests: a reader is refused on both; a token whose manage role was removed after the page opened is refused at save time, and nothing changes (B19); the spec is regenerated.
- [ ] Implement. Commit `feat: add default arrangement routes` and push.

### Task 17 — Share and default controls

**Files** Modify `Components/ArrangementControls.razor` and `GraphExplorer.razor`. Test `GraphExplorerArrangementTests.cs`.

**Interfaces**
- With `session.CanManage`, the toolbar adds **Save as shared**, plus **Mark as default** or **Clear default** on an open shared arrangement. Before saving a default with a new focus, the dialog warns "This will stop being the default for <old focus label>." (B18).
- A 403 response keeps the layout memory and the view, and says "You can't change this arrangement. Use Save as to keep your own copy." (B19).

- [ ] bUnit: a reader sees none of the manager controls; a manager sees them; the refocus warning appears; a 403 keeps the held positions and shows the message.
- [ ] Implement. Commit `feat: share and default controls in the explorer` and push.

## Increment 5 — Find views

### Task 18 — List and open for an entity

**Files** Modify `Store/Arrangements.cs`, `ArrangementRoutes.cs`, the contracts and the spec. Test `ArrangementStoreTests.cs` and `ArrangementApiTests.cs`.

**Interfaces**
- Contracts: `ArrangementSummary(Guid Id, string Name, string Scope, PublishedKey Focus, string FocusLabel, Actor LastSavedBy, DateTimeOffset SavedAt, bool IsDefault, bool FocusAvailable, bool Mine, bool NewOrChanged)` and `ArrangementPage(IReadOnlyList<ArrangementSummary> Items, string? NextCursor)`. `NewOrChanged` stays false until Task 28.
- `GET /api/arrangements?q=&focus=&cursor=&limit=` lists the caller's personal arrangements and every shared one, never other readers' personal ones. `q` matches the name or focus label, ignoring case. `focus` is an encoded `PublishedKey`. The order is default first, then the caller's own newest first, then other shared by name. The limit is 1–100, default 50.
- `POST /api/arrangements/open` with `OpenForEntityRequest(PublishedKey Focus)` returns an `ArrangementOpenPage`, with `Views` set to the summaries for that focus in the picker order (B28) and `Chosen` set to the caller's newest personal arrangement for the focus, else the default, else null. When `Chosen` is null, `Entities` and `Relationships` are empty.

- [ ] Tests: another reader's personal arrangement never appears; `q` filters by name and by focus label; the entity open chooses own-latest over the default and the default over nothing, with matching `Views`; the order of `Views` is as stated.
- [ ] Implement. Commit `feat: list arrangements and choose one for an entity` and push.

### Task 19 — Open an entity on its best view

**Files** Modify `GraphExplorer.razor`, `WorkspaceClient.cs` and `ArrangementSession.cs`. Test `GraphExplorerArrangementTests.cs`.

**Interfaces**
- On the `/graph/{Key}` entry, the page starts `OpenForEntity` and the first one-hop traversal together. When `Chosen` is null, it uses the traversal exactly as today. Otherwise it discards the traversal and opens the chosen arrangement as in Task 12, using page one from this response.
- `ArrangementSession.Views` holds the picker entries for the current focus. Following an entity refreshes them with `GET /api/arrangements?focus=` and never opens one (B13).

- [ ] bUnit: with no views, exactly one traversal is used and no arrangement opens; with an own arrangement, it opens and the traversal is discarded; with a default, the default opens; following updates `Views` without changing the layout.
- [ ] Implement. Commit `feat: open an entity on its best arrangement` and push.

### Task 20 — View picker and arrangements list

**Files** Create `Components/ViewPicker.razor` and `Pages/Arrangements.razor` (`@page "/graph/arrangements"`). Modify `GraphExplorer.razor` and the workspace navigation. Test `runtime/RuntimeKnowledge.Tests/ViewPickerTests.cs`.

**Interfaces**
- The picker is a native disclosure button labelled "<open name> · <n> views", or "Automatic placement · <n> views". It's visible in normal and maximised layouts. The list shows the default, the reader's own views, the other shared views, then **Automatic placement**. Each entry shows the name, personal or shared, the last saver and when, and the open entry has `aria-current="true"`. Choosing one opens it in one activation. **Automatic placement** starts `ReadKind.First` with an empty memory. A link goes to all arrangements.
- The list page has a search box bound to `q`, and rows with the name, focus label and source, scope, a default badge, the saved time, and "Focus unavailable" when the focus is gone. Each row links to `graph/arrangement/<id>`.

- [ ] bUnit: the entries appear in order; choosing opens it; **Automatic placement** resets; keyboard activation works; the list filters by `q`; other readers' personal arrangements are absent.
- [ ] Implement. Commit `feat: add the view picker and arrangements list` and push.

## Increment 6 — Changes since saving

### Task 21 — Change flag and unavailable focus

**Files** Modify `Store/Arrangements.cs`, `Store/ArrangementGraph.cs`, the contracts and the spec. Test `ArrangementOpenTests.cs`.

**Interfaces**
- Contracts: `ArrangementChange(bool Changed, int UnavailableCount)`, set on the last page only. `ArrangementOpenPage` gains `bool FocusUnavailable`.
- The last page counts unavailable keys across all slices. When the count is 0, it recomputes the fingerprint (Task 8) and compares it with the saved one, and `Changed` is true if they differ. When the count is greater than 0, `Changed` is true.
- If the focus is unavailable, page one has `FocusUnavailable = true`, no entities and no cursor.

- [ ] Tests:
  - an activation with identical edges gives `Changed = false`;
  - a new published neighbour of a held entity in the direction gives `Changed = true`, while one only in the other direction gives false;
  - a removed held entity gives true with a count of 1;
  - an annotation gives false;
  - a label change gives false;
  - a removed focus gives `FocusUnavailable`.
- [ ] Implement. Commit `feat: report changes to an arrangement's own entities` and push.

### Task 22 — Change notice

**Files** Modify `GraphExplorer.razor` and `Pages/Arrangements.razor`. Test `GraphExplorerArrangementTests.cs`.

**Interfaces**
- After the last page with `Changed`, a polite status shows "This arrangement's entities have changed since it was saved. <n> saved entities are no longer available.", or the first sentence alone when n is 0. No notice is shown when `Changed` is false (B30).
- With `FocusUnavailable`, the page shows "This arrangement's focus is no longer available." and draws nothing. **Delete** stays available when `canChange` is true (B24).

- [ ] bUnit for both messages, the absent notice, and the unavailable-focus path.
- [ ] Implement. Commit `feat: tell readers when an arrangement's entities changed` and push.

## Increment 7 — Soon after (P2)

### Task 23 — Move several together (B3)
**Files** `graph-diagram.mjs`, test `graph-explorer-renderer.test.mjs`. Set `boxSelectionEnabled: true`, `selectionType: 'additive'` and `autounselectify: false`. Shift-click toggles selection, and shift-drag on empty canvas draws a box. Plain drag on empty canvas still pans. `dragfree` reports every selected node. Tests: a group drag keeps relative positions and holds all of them; a plain background drag pans. Commit `feat: move several nodes together`.

### Task 24 — Reset layout and undo (B7)
**Files** `GraphExplorer.razor`, test `GraphExplorerHoldTests.cs`. **Reset layout** calls `memory.Reset()` and `Read(First)`. **Undo reset** appears while `CanUndoReset` is true, and runs `UndoReset()` then `Read(First)`. Any move, save or departure calls `ForgetUndo()`. Tests cover each path. Commit `feat: reset to automatic placement with undo`.

### Task 25 — Unsaved changes (B15)
**Files** `ArrangementSession.cs`, `GraphExplorer.razor`, test `GraphExplorerArrangementTests.cs`. `bool HasUnsavedChanges(LayoutMemory memory, PublishedKey focus, string direction)` compares with the open record within 0.5 units. With no arrangement open, any held entry counts as unsaved. The picker, the list links, **Reset layout** and navigating away show a `<dialog>` with **Save** (when allowed), **Save as**, **Discard** and **Cancel**. Leaving the page registers `beforeunload` through JS interop while unsaved. Tests cover each trigger and button. Commit `feat: warn before losing unsaved layout`.

### Task 26 — Newer save conflict (B20)
**Files** `ArrangementControls.razor`, test `GraphExplorerArrangementTests.cs`. On a 409 `versionConflict`, show "This arrangement has changed since you opened it." with **Save as**, **Open newer** (open again by id) and **Replace**. **Replace** re-reads the current version and saves with it after a confirm. Tests cover all three. Commit `feat: resolve arrangement save conflicts`.

### Task 27 — Mark entities new to an arrangement (B22)
**Files** `graph-diagram.mjs`, `GraphDiagram.razor`, `GraphExplorer.razor`, and tests in both suites. When an arrangement opened with `Changed`, nodes placed by expansion that the record doesn't hold get class `new-to-arrangement`, with a 3 px dotted border and an "(new)" suffix on the label. **Dismiss marks**, **Save** or a follow clears them. Commit `feat: mark entities new to an arrangement`.

### Task 28 — New or changed shared views (B29)
**Files** `Store/Arrangements.cs`, `ArrangementRoutes.cs`, `ViewPicker.razor`, and tests `ArrangementStoreTests.cs` and `ViewPickerTests.cs`. Opening a shared arrangement upserts `arrangement_views (reader, id, seen_at = now)`. `NewOrChanged` is true for shared arrangements with no view row, or with `changed_at > seen_at`, never for personal ones. The picker button adds "· new or changed" when any entry is, and the entries show a "New or changed" badge. Tests cover a never-seen view, one seen and then saved again, one seen and then marked as default, and personal ones. Commit `feat: show new or changed shared views`.
