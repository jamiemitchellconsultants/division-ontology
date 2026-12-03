---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 4. Share and set defaults

Deliver B16, B17, B18 and B19, respecting Q5, Q6 and Q7. The deployable result: managers share arrangements, look after any shared arrangement, and mark one per entity as its default. Readers can copy shared arrangements but not change them.

## Task 15 — Shared arrangements and defaults in the store

- [ ] Extend `ArrangementStoreTests` with `manager = new Actor("https://issuer.test", "manager")` and `manager2`:

  | Case | Expect |
  | --- | --- |
  | `manager` creates `shared` "Team view" | Saved, scope `shared` |
  | `manager2` creates `shared` "team VIEW" | `arrangementNameTaken` |
  | A reader creates personal "Team view" | Saved (separate namespace) |
  | `manager2` saves, renames and deletes `manager`'s shared arrangement | Each succeeds, and `LastSavedBy` is `manager2` |
  | A reader saves `manager`'s shared arrangement | `arrangementNotAllowed` |
  | `manager` saves a reader's personal arrangement | `arrangementNotAllowed` |
  | Mark A as default for `hub`, then B | B `IsDefault`, A not, and A is still shared |
  | Mark a personal arrangement | `invalidArrangement` |
  | `ClearDefaultAsync(hub)` | No default for `hub` |
  | Save the default B with focus `s0` | `hub` has no default; one `arrangementDefaultCleared` event in the same position range as the save |
  | Delete the default | Default cleared |
  | Mark or clear | `changed_at` of the affected arrangements is updated, and `version` is not |
  | Rebuild after all of the above | Digest equal, `arrangement_defaults` equal |

- [ ] Implement the scope rules in one private `RequireCanChange(record, actor, canManage)`. `MarkDefaultAsync` checks the expected version, replaces any existing default row for the focus (appending `arrangementDefaultCleared` for the old one first), and appends `arrangementDefaultMarked`. Replay applies both default events to `arrangement_defaults` and `changed_at`.
- [ ] Commit `feat: share arrangements and mark defaults` and push.

## Task 16 — Default routes and permission checks

- [ ] In `ArrangementApiTests`: a reader gets 403 on `POST /api/arrangements/{id}/default` and `POST /api/arrangements/defaults/clear`. A manager succeeds with 204. A manager token without the manage role (simulating removal after the page opened) gets 403 on a shared save, and the row is unchanged.
- [ ] Implement both routes under `Identity.ManagePolicy`. Regenerate and commit the spec. Commit `feat: add default arrangement routes` and push.

## Task 17 — Share and default controls

- [ ] In `GraphExplorerArrangementTests`:

  | Setup and action | Observable result |
  | --- | --- |
  | Session `CanManage = false` | No **Save as shared**, **Mark as default** or **Clear default** |
  | Session `CanManage = true`, no open arrangement | **Save as shared** |
  | Manager, open shared arrangement that isn't the default | **Mark as default**; clicking posts with the version |
  | Manager, open default; focus followed to `s0`; **Save** | Dialog text "This will stop being the default for hub · fixture/T." before the PUT |
  | Save answers 403 `arrangementNotAllowed` | The held positions are unchanged in the next render; the text "You can't change this arrangement. Use Save as to keep your own copy." is shown |

- [ ] Implement it in `ArrangementControls.razor`, with `CanManage` from `WorkspaceSession`. Commit `feat: share and default controls in the explorer` and push. This ends the increment: post the handoff and stop.
