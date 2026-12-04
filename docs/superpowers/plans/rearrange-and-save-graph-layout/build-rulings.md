---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-build
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Build rulings

These are the decisions the developer made during the build of feature #305 where the plan or spec was silent, in conflict or wrong. Each one states why it was made and what it costs if it turns out wrong. Rulings that change architecture text are flagged for the architect in the last section. The spec (`02-behaviours.md`) and the architecture (`03-architecture.md`, ADRs 0049 to 0052) remain the authority.

## Increment 1 — Move and hold

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R1 | A Reset while an undo is pending is a no-op (no Changed, keeps the first snapshot). ForgetUndo does not raise Changed. Changed in increment 7: Reset now always empties held positions and keeps the older snapshot, and Replace forgets the undo. | Hold, Hold, Replace, Reset, UndoReset, Reset then gives the 6 Changed events the test expects. | One test constant. |
| R2 | `holdNode(state, id, x, y)` takes `state = { positions, occupancy }` (the renderer's maps), mutates it and returns it. | The plan left `state` undefined. | An internal signature. |
| R3 | Held nodes get no `parents` entry (outward default of −π/2) instead of `parents[id]=id`. | A self-parent gives `atan2(0,0)`. The effect is the same and less odd. | Placement angle of children of held nodes. |
| R4 | "Click where to put <label>" and "Moved <label>" are announced for Move and keyboard moves. Drags are not announced. | Q5 lists no move announcement, and it avoids chatter. | One status line. |
| R5 | Task 5 implements and unit-tests the measure.mjs checks and wires the run.mjs steps. Running the full Playwright regression on the live stack is left to acceptance. | The stack was not available in the build session. | Wiring bugs in run.mjs found later. |
| R6 | The local SDK rewrites `runtime/RuntimeKnowledge.Web/packages.lock.json` on build. Never stage it. Restore it with `git checkout` after dotnet runs. | The older runtime pack differs from the pinned SDK that CI uses. | None. |
| R7 | The renderer keeps the generation's full held map and applies it to nodes that arrive in later renders. | A held entry not applied to later arrivals is a B6 gap. | One extra review round. |

## Increment 2 — Maximise

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R8 | Escape while a Move is armed only cancels the Move. Maximise restores on a later Escape. | One key, one action. | An extra Escape press. |

## Increment 3 — Save and open arrangements

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R9 | Migration 010 creates schema `workspace_state` (USAGE to `workspace_api`) for `arrangement_views`. | The table sits outside the generation-scoped rebuildable projections, as ADR 0049 says. | One schema name. |
| R10 | When a render model carries an arrangement View, the explorer's same-focus restart viewport capture and restore is skipped. The model View wins. | Increment 1's restart restore conflicts with the saved view. | One extra viewport jump. |
| R11 | The renderer's per-cell occupancy count (O(1) `holdNode` and `putAt`) is folded into Task 12. | Task 12 is the first to restore up to 1,500 held positions. | Q1 and Q4 risk deferred. |
| R12 | Task 9 amends migration 010 to GRANT DELETE on `workspace_projection.arrangement_defaults`. Once increment 3 ships, 010 is frozen. | Deleting an arrangement must clear its default, and 010 is not deployed yet. | None. |
| R13 | The implementer's corrected fingerprint test is accepted over the plan's example. | The plan's incoming example over {s1} was wrong, as hub→s1 is also incoming. | None. |
| R14 | `arrangementDeleted` uses a dedicated payload record (ArrangementId, Version) instead of the full ArrangementEvent with nulls. | Schema v1 is in no real journal yet. | None. |
| R15 | The digest expression is `encode(sha256(convert_to(positions::text,'UTF8')),'hex')`, replacing the plan's `positions::text::bytea`. | The plan's cast throws for keys with quotes or control characters, so any reader could break a rebuild (Q7). | None. |
| R16 | Reload of the open arrangement (including after a contribution save) keeps held positions and re-applies the saved view. Refined by R18. | B6 (restart keeps held positions) governs Reload. B14's "opening replaces" applies to opening a different arrangement. | A one-line change. |
| R17 | The scheduler's Start does not traverse the focus when restored entities already reach the cap. | Matches B14: expansion stops and says so. | One extra request at the cap. |
| R18 | Refines R16. Reload re-opens the arrangement from page one only when the current focus equals the arrangement's focus, or when paging was cut short or stale. Otherwise it is a normal query Reload at the current focus. Held positions survive either way. The "keep moves" exemption depends on the read's origin (Reload, Saved, Retry), not on arrangement identity. | A fresh route open must still replace held positions (B14), and B6 says a restart keeps the current focus. | A small UX difference. |
| R19 | Two reviewer minors are fixed in Task 13: Escape during a busy request no longer hides the save result, and Save as replaces the address (`NavigateTo` replace, pre-seeded entry). | Hiding the result breaks B8. A stale address risks saving the wrong arrangement after a refresh. | A small extra change. |
| R20 | Task 14 adds a database-level proxy for Q1 (open page one against one-hop traversal on the 450-entity fixture, median of five, asserted ≤1.10×) and measures how long a save holds the journal head lock. | The live Playwright run could not execute in the build session. The live harness stays the authority at acceptance. | An extra test. |
| R21 | Compute the relationship fingerprint before taking the journal head lock, in its own read transaction. Then lock, validate, append and apply. | Workspace writes should not wait on about 900 AGE queries. A contribution committing in between only risks a harmless later "changed" notice. | A rare false change notice. |
| R22 | Extends R21. Replace the per-key `NeighborsAsync` loop in `FingerprintAsync` with one bounded set-based query per scope, chunked, with an identical result. Later replaced by R55's plain SQL. | It removes about 900 prepared AGE round trips and the plan-flip exposure. Tests pin the hashes. | None if results are identical. |
| R23 | Task 21 (increment 6) adds a single-page (≤200 entities) case to `ArrangementPerformanceTests`. | The last-page fingerprint lands on page one in that case. | A Q1 regression goes unseen. |
| R24 | For a KeepHeld read, a 404 means "arrangement gone". Close it, fall back to a query Reload at the current focus and direction keeping held positions, and announce it. Only a fresh route open clears the frame. | B12 applies to opening a link. B10 and B19 keep the reader's work. | A reader loses held positions on a deleted arrangement. |
| R25 | Digest arrangements as `(to_jsonb(a) - 'generation')::text` ordered by id. A replayed v>1 update must keep the same scope and owner, otherwise `invalidJournal`. | The first digest left out owner and audit columns, and replay did not protect scope or owner. | A silent divergence on rebuild. |
| R26 | Replay re-validation may only ever loosen once events ship. Recorded as a code comment beside the validators. | Tightening would make a rebuild reject old journals. ADR edits stay with the architect. | A rebuild rejects shipped events. |
| R27 | Accept the fixer's broader under-lock recompute (also when any non-arrangement event was appended since the pre-lock read). Accept rejecting C0 control characters, including newlines, in keys. | Published keys are IRIs, never multi-line. | An extra recompute. A legacy key with a newline could not be saved. |
| R28 | The late-result guard snapshots the route entry but not the exploration generation. | Within one route entry a successful save should still become the open arrangement after a Reload or direction change. Traced paths show no harm. | A save completing after a Reload opens on the reloaded view. |

## Increment 4 — Share and set defaults

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R29 | `arrangementDefaultMarked` and `arrangementDefaultCleared` are appended with no aggregate (aggregate_id and aggregate_revision null). Payload is `ArrangementDefaultEvent(Guid ArrangementId, int Version, PublishedKey Focus)`, with Version the arrangement's current version. Replay needs a recorded snapshot and checks the arrangement is live, shared, at that version and (for Cleared) the focus's current default. | Marking does not bump the version, and the journal's `UNIQUE (aggregate_id, aggregate_revision)` would collide with the unchanged version. | The event shape (not shipped). |
| R30 | Marking the current default again, and clearing a focus with no default, are no-ops that append nothing. | Two managers acting at once both succeed. | One test. |
| R31 | Task 17 adds the WorkspaceClient mark and clear methods. | No task's file list held them, and the client follows the UI that uses it. | None. |
| R32 | Parked items are folded in by file. Task 15 pre-checks name clashes before the pre-lock fingerprint (unless ReplaceExisting). Task 16 fixes the 409 conflict schema and 403 wording. Task 17 adds aria-disabled while busy, gates Delete while pages load, and replaces the deleted arrangement's address. | Each fix sits in the file its task already changes. | A small extra scope per task. |
| R33 | The client methods are `MarkDefaultArrangement` and `ClearDefaultArrangement`, not R31's wording. | Existing WorkspaceClient methods carry no Async suffix. | A rename. |
| R34 | `ClearDefaultRequest` gains a required `Guid ArrangementId`. The store clears only when that arrangement is the focus's current default, otherwise it is a no-op (R30 style). After a no-op mark or clear the UI re-reads the arrangement. | A stale page's Clear default could clear another manager's newer default. The contract is unshipped. | One request field. |
| R35 | The B18 warning is made fresh on the client. When a Save changes the focus, the UI re-reads the open arrangement (GET) before deciding whether to warn, and updates its local record. No server flag or new error code. | The global constraints fix the error codes. | A manager marking the default between that GET and the PUT has it cleared without the saving manager being warned. |
| R36 | Replace over a shared default deletes it and its default with no warning. Parked; kept by R45. | Consistent with B8 and B17 (Replace is a delete, and delete removes the default). | A manager surprised that the default went. |
| R37 | R29's payload Version and no-aggregate events go beyond ADR 0049's wording ("focus key and arrangement id") as a superset. | ADR edits belong to the architect, so it goes in the handoff. | The ADR text lags the code. |

## Increment 5 — Find views

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R38 | `ArrangementOpenPage` gains trailing `IReadOnlyList<ArrangementSummary>? Views = null, Guid? Chosen = null`. When Chosen is set, `Arrangement` is the chosen record and the page fields are its page one exactly as OpenAsync returns. When null they are empty and NextCursor is null. | `Arrangement` already carries the record, so Chosen needs only the id. | The contract shape (unshipped). |
| R39 | `Mine` means Owner equals the viewer (personal or shared). Order is tier 0 defaults (by `lower(name)`, id), tier 1 the viewer's own non-default (SavedAt newest first, then id), tier 2 other shared (by `lower(name)`, id). B13's Chosen considers only the viewer's personal arrangements (newest SavedAt), then the default. | B28 says "the other shared", so own includes a manager's own shared views. | The order within a manager's picker. |
| R40 | The list loads the viewer's visible rows (filtered by focus in SQL when given), resolves distinct focus labels and availability in one batch against the active snapshot (fallback label is the key Identifier, FocusAvailable false), filters `q` in memory (trimmed, case-insensitive substring of name or label), then orders and pages with an opaque keyset cursor over the R39 tuple. The list cursor carries no snapshot (no `staleCursor`), and a malformed one gives `invalidCursor`. | Labels live in the graph, so filtering must follow resolution. | Per-request work grows with the viewer's visible arrangements. |
| R41 | Views for one focus (open-for-entity's Views and the explorer's `GET ?focus=`) are the first 100 in picker order (`limit=100`). The picker count shows "100+" when NextCursor is non-null. | The size was unspecified. | A rare count wording. |
| R42 | Open-for-entity runs only for a fresh `/graph/{Key}` route entry's First read, controlled by a flag on GraphRead. Automatic placement uses a First read with it off, closes the open arrangement, clears held positions and replaces the address with the graph address. | Otherwise Automatic placement would reopen the chosen view. | None. |
| R43 | Task 19 owns `ArrangementSession.Views`. It refreshes with `GET ?focus=&limit=100` whenever the shown focus changes without an open-for-entity (Follow, Back, Reload to another focus), after an arrangement opens by link or picker, and after the controls report save, rename, delete, mark or clear. A refresh never opens or moves anything, and a failed refresh keeps the old list. | B28's picker count must be true for the current focus. | A few extra GETs. |
| R44 | Choosing a view in the picker opens it through the same path as the arrangement link route. The address shows `graph/arrangement/<id>` and follows Save as's replace handling so explorer Back still works. | Address and history behaviour was unspecified. | One history entry more or less. |
| R45 | R36 stays parked. The picker now shows the default badge, so a manager sees the default before choosing Replace. A warning would be a new behaviour to raise with the analyst at acceptance. | No new behaviour without the analyst. | A surprised manager. |
| R46 | `focus` in the list query is `Uri.EscapeDataString(key.StorageKey)`. A malformed one gives 422 `invalidArrangement`. | Storage form is the key's canonical serialisation, and no query-string key encoding existed. | A client encoding change before release. |
| R47 | An entity entry that opens its chosen view keeps the address `/graph/{Key}`. `OpenArrangement` takes an already-fetched page one rather than duplicating it. | The reader asked for the entity, and the picker shows which view opened. | A copied link reopens the best view, not that exact view. |
| R48 | Task 20 adds a "views unknown" state to `ArrangementSession` for a failed list. The picker reads "<open name or Automatic placement> · views unavailable" and opening it retries the list. | B28's count must not claim 0 when unknown. | One wording. |
| R49 | A picker choice is marked (`GraphRead.Picked`). Its 404 keeps the frame, memory and open arrangement as R24 does, announces "That view no longer exists." politely and re-lists the views. The address is replaced with `graph/arrangement/<id>` only after the picked page one applies. A picked open re-lists the views. A chosen best view's later-page 404 joins the R24 handling. | R24's principle: only a fresh route open clears the frame. R43 needs the re-list. | None beyond a little code. |
| R50 | B24 for open-for-entity's Chosen goes to increment 6: Chosen skips a view with FocusAvailable false. | B24's increment is 6. | An entity entry opens a view for an unavailable focus until then. |

## Increment 6 — Changes since saving

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R51 | `ArrangementOpenPage` gains trailing optional `ArrangementChange? Change = null, bool FocusUnavailable = false` after Views and Chosen. | Later increments add optional properties at the end, and the contract is unshipped. | The contract shape. |
| R52 | Change and FocusUnavailable come from the shared page path, so every route returning a last page carries them (openArrangement, KeepHeld re-open, open-for-entity's page one when it is the last). Open-for-entity never chooses a view whose focus is unavailable (R50). | One path avoids drift. | None. |
| R53 | The change notice is its own polite status line, separate from `arrangementNotice`, cleared on the next open, Reload or follow. FocusUnavailable keeps the arrangement open in the session (controls rendered without a graph) so Delete is reachable. Save, Save as and Automatic placement are hidden without a graph. It draws nothing and announces "This arrangement's focus is no longer available." | B24. Neither status should clobber the other. | The layout of one rare state. |
| R54 | Task 22 starts with a pure-move refactor commit taking view coordination out of the explorer, then fixes the Escape ordering (MoveArmed, DialogOpen and FormFocused take Escape before an open picker), then adds the notice. If the move is not clean, the implementer stops and reports. | The final review recommended the extraction before increments 6 and 7 add more. | Extra scope in Task 22. |
| R55 | The fingerprint (save and last page) reads AGE label tables in plain SQL, one join, both scopes, no chunking. ADR 0050's per-entity stored fingerprint is not used. Performance tests assert save and last page each ≤ 10 s at the 5000-entity cap, in both directions. Supersedes R22's query approach. | At the cap on "wide", one 200-key fingerprint query exceeded the 30 s command timeout. The plan forbids new columns after migration 010. | A large arrangement could not be saved or reopened. |
| R56 | Accept the singular "1 saved entity is no longer available." and clearing the change notice on Save and Delete. | B30 does not fix the wording. "Since it was saved" stops being true. | One string, or a notice gone a step early. |
| R57 | Three items are re-parked to increment 7, owned by Task 25's B15 gate: `NewViewEntry` moving after a pick succeeds, the failed-pick wording "These graph results have changed.", and Retry and Reload both showing after a failed pick. | B15 must intercept every route that replaces the view anyway. | A rare save and pick race ends in a 409 and one misleading status until then. |
| R58 | "Unavailable focus detected on page 0 only" is closed, not a gap. | Availability depends only on the active snapshot, and a cursor from another snapshot is `staleCursor`. | None. |

## Increment 7 — Soon after (P2)

| Id | Decision | Why | Cost if wrong |
| --- | --- | --- | --- |
| R59 | Reset layout keeps an open arrangement open. It then shows as unsaved and the address is unchanged. | B7: resetting does not change any saved arrangement. It changes only the screen. | An extra Discard for a reader who wanted it closed. |
| R60 | One "leaving the current view" gate that every view-replacing route passes: picker choice, Automatic placement, Reset layout, in-app links and browser Back and Forward away from the explorer (`LocationChangingHandler`), and `beforeunload` via `guardUnload`. The explorer's own address replacements bypass it. Follow and direction changes are not gated. Dialog: Save (when allowed) or Save as proceeds only on success, Discard proceeds, Cancel or Escape stays and returns focus to the triggering control. Task 25 also owns R57. | B15 also covers Automatic placement. Layout memory keeps held positions on Follow. | One dialog too many or too few on a rare route. |
| R61 | Task 28 tests the real invariant, not the plan's rebuild row: `arrangement_views` survives a rebuild and `changed_at` replays from event times, so NewOrChanged after a rebuild equals NewOrChanged before it. | `arrangement_views` lives in `workspace_state`, outside the rebuildable projections. The build confirmed it. | After a rebuild readers would see all shared views marked new, or none newly. |
| R62 | Selection type is `'single'`, overriding the plan's `'additive'`. A plain click replaces the selection, shift-click adds or toggles, shift-drag on empty canvas box-selects. | B3 wins over the plan. `'additive'` made click, click, drag move all three nodes. | One option value. |
| R63 | A successful save defines the view. In `ArrangementSaved`, when no reset or undo happened since the capture, replace held with the saved record's positions (`memory.Replace`), releasing held keys outside the saved view. | The capture saves drawn entities only (B9). A marker that saving cannot clear is worse than forgetting an invisible move. | A move of an entity outside the saved view is forgotten on save. |
| R64 | The Rename, Delete and Mark-default conflict message offers an **Open newer** action, not picker advice. It passes Task 25's unsaved gate (`ConfirmLeaving`) before re-opening by id. | Choosing the open view in the picker only closes the picker (R44), a dead end. | One extra dialog when the layout is unsaved. |
| R65 | A write by a reader (save, Save as, Replace, rename, mark or clear default) also upserts that reader's view mark for that arrangement in the same transaction (`seen_at` is the new `changed_at`). | B29 is about changes made by others. Flagging your own change is noise. | A manager does not see their own change flagged. |
| R66 | Accept that a budget-refused open (page one over 5 MiB) records the mark, and that marks of deleted arrangements stay. | Rare, and the rows are tiny. A cleanup can come later. | One view not flagged after a failed open. A slowly growing table. |
| R67 | Marks are kept across a rebuild, as built. They are not cleared as `03-architecture.md` line 21 says. | `changed_at` replays from event times, so kept marks stay accurate, and readers are not shown every shared view as new after maintenance. | The architecture text lags the code. |
| R68 | A KeepHeld re-open of the same arrangement that returns a newer version while the layout is unsaved keeps the held positions and the opened version for saving, so the next Save meets B20's conflict dialog. It takes only the name, default and IsDefault from the newer record, as `RefusedAsStale` does. Without unsaved changes it adopts the newer record. No dialog on Reload. | A question after every note save would be worse. | The reader keeps working on an older version until their Save is refused. |
| R69 | Replaces Task 24's `layoutChanges` and `capturedLayoutChanges` counter with `memory.Revision` captured at capture time. `ArrangementSaved` replaces held with the record only if the revision has not moved. Moves, resets and undos all bump it. | One mechanism. A move during a save survives and stays unsaved. | None. |

## Accepted and parked

These were parked at the end of a wave and were still true of the shipped code.

- A focus placed beside a neighbour, not at the origin, when a held node occupies the origin cell. B6 only requires that unheld nodes go around held ones. Cost: focus sits beside a neighbour.
- Expansion, save and coverage statuses stay visible in the maximised stage. B25 keeps the expansion status available. Cost: the Q8 bottom check may fail in a live run when coverage gaps are long at phone width.
- The capture-phase Escape listener can leave an unhandled promise on a teardown race. R8 applies only when focus is in the diagram host, and future menus need their own mark. Cost: console noise.
- The R35 re-read takes only `IsDefault`, so the warning can name the page's old focus when another manager re-saved at a new focus. The PUT then fails 409 `versionConflict` and nothing persists. Keeping the local version is what makes B20 detection work. Cost: one confusing warning before a conflict. Side issue #355.
- R68's keep-or-adopt test uses the full Unsaved (focus and direction differences count). A direction-only change followed by a newer Reload shows v1 positions on v2's page with no marker. The next Save still meets B20. Cost: one silent mixed view until the next Save. Fix by deciding on held-against-record positions only. Side issue #349.
- Under R68 a refocused newer default gives a spurious B18 warning naming the old focus before the 409, and "(new)" marks compare against the kept v1 record. Cost: one confusing warning. Side issue #355.
- About 75 module-interop `canvas.Invocations` and `diagram.Invocations` reads, and a few `SpinUntil` pollers over component state, keep a theoretical enumeration race (`NewMarks.cs:34` is the most exposed). A `BunitJSInterop` overload of the snapshot helper closes it. Cost: an occasional flaky red. Side issue #350.
- GraphExplorer structure follow-up: one `pendingFocus` target instead of per-feature flags, and an explicit view-lifecycle object owning the late-result guards. Cost: future changes keep paying for shared mutable state. Side issue #348.

Other follow-ups from the build are side issues too: the fingerprint's cost growing with catalog syncs (#351), clearing view marks of deleted arrangements (#352, R66), "Retry to finish opening" naming a missing control (#353), and the graph harness exiting 0 when incomplete (#354).

## For the architect

These rulings differ from architecture text, or go beyond it. ADR and architecture edits belong to the architect.

- **R29 and R37.** ADR 0049 says the default events carry "focus key and arrangement id". As built, the payload also carries Version, and the events have no aggregate (null aggregate_id and aggregate_revision). ADR 0049's wording lags the code.
- **R55.** ADR 0050's per-entity stored fingerprint fallback was not taken. The fingerprint reads the AGE label tables in plain SQL, because the plan forbids new columns after migration 010. Save and last page measure well inside the 10 s bound at the 5000-entity cap.
- **R67.** `03-architecture.md` line 21 says a rebuild clears reader view marks and that they record the version. As built, marks survive a rebuild and store the `changed_at` the reader saw. Clearing them would be one DELETE in the rebuild if the architect wants it.
- **R34.** `plan.md` and `i4-share-and-defaults.md` still show `ClearDefaultRequest(Focus)` without `ArrangementId`. The shipped request is `ClearDefaultRequest(Focus, ArrangementId)`. The clear status text is now "“X” is no longer the default for L."
