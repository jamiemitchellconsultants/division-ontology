---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 7. Soon after (P2)

Deliver B3, B7, B15, B20, B22 and B29, respecting Q3 and Q5. Each task is deployable on its own. Several touch the same files (`graph-diagram.mjs`, `GraphExplorer.razor`), so build them in order, one commit each.

## Task 23 — Move several together (B3)

- [ ] Renderer tests with headless Cytoscape (`boxSelectionEnabled: true`, `selectionType: 'additive'`, `autounselectify: false`):

```js
test('a group drag holds every selected node and keeps their offsets', async () => {
  // draw a, b, c; select b and c; shift b by (+100, +50) and emit dragfree on b with c also moved by Cytoscape
  // expect moved to receive b and c with offsets unchanged relative to each other, and a not reported
});
```

  Also check that selection is cleared on a plain background tap, and that a plain background drag with no modifier pans (`userPanningEnabled` stays true).
- [ ] Implement it: in `dragfree`, report `cy.$(':selected').union(event.target)` positions. Keep the app's `inspected` class separate from Cytoscape's selection. Commit `feat: move several nodes together` and push.

## Task 24 — Reset layout and undo (B7)

- [ ] In `GraphExplorerHoldTests`: **Reset layout** clears `held` in the next generation's model and starts `ReadKind.First`; **Undo reset** appears and restores the previous `held`; a `NodesMoved` after the reset hides **Undo reset**; **Reset layout** never calls an arrangement route.
- [ ] Implement it. Commit `feat: reset to automatic placement with undo` and push.

## Task 25 — Unsaved changes (B15)

- [ ] In `GraphExplorerArrangementTests`:

  | Setup and action | Observable result |
  | --- | --- |
  | Open P1, move a node by 0.4 units | No unsaved marker |
  | Move by 5 units | "Unsaved changes" marker, announced politely |
  | Then choose S1 in the picker | Dialog with **Save**, **Save as**, **Discard** and **Cancel**; **Cancel** keeps P1 open; **Discard** opens S1 |
  | No arrangement open, one node held, choose **Reset layout** | Dialog without **Save** |
  | Unsaved, then navigate to `/graph/arrangements` | The dialog appears through a `NavigationManager.RegisterLocationChangingHandler` |
  | Unsaved | JS `graphExplorer.guardUnload(true)` invoked; after **Save**, `guardUnload(false)` |

- [ ] Implement `ArrangementSession.HasUnsavedChanges`: positions are compared within 0.5 units, along with focus and direction, and the viewport isn't compared. Commit `feat: warn before losing unsaved layout` and push.

## Task 26 — Newer save conflict (B20)

- [ ] In `GraphExplorerArrangementTests`: a PUT answering 409 `versionConflict` shows "This arrangement has changed since you opened it." with **Save as**, **Open newer** and **Replace**. **Open newer** re-opens by id. **Replace** asks for confirmation, GETs the record, and PUTs with its version and the current positions. **Save as** opens the name dialog.
- [ ] Implement it. Commit `feat: resolve arrangement save conflicts` and push.

## Task 27 — Mark entities new to an arrangement (B22)

- [ ] Renderer test: with `model.newToArrangement = ['c']`, node `c` has class `new-to-arrangement` and the label suffix " (new)"; a later model with an empty list removes both.
- [ ] bUnit: after an open whose last page has `Change.Changed`, nodes merged by expansion that the record doesn't hold are listed in `newToArrangement`. **Dismiss marks**, **Save** and a follow each clear the list.
- [ ] Implement it. The style is a `3px` dotted border in `--graph-ink`. Commit `feat: mark entities new to an arrangement` and push.

## Task 28 — New or changed shared views (B29)

- [ ] Store tests with reader R:

  | Case | `NewOrChanged` for R |
  | --- | --- |
  | Shared S never opened by R | true |
  | R opens S | false |
  | A manager saves S again | true |
  | R opens S; a manager marks S as default | true |
  | Any personal arrangement | false |
  | After a rebuild | true for every shared arrangement (view marks are not replayed, by design) |

- [ ] bUnit: the picker button text gains " · new or changed" when any entry is, and entries show a "New or changed" badge.
- [ ] Implement it. `OpenAsync` and `OpenForEntityAsync` upsert `workspace_state.arrangement_views` for a shared arrangement in their read transaction (switch that transaction from `RepeatableRead` read-only to read-write for this upsert only). `ListAsync` computes the flag with a left join. Commit `feat: show new or changed shared views` and push. This ends the build: tick the build criteria and hand off to the user phase.
