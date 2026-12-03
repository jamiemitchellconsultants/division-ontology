---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 6. Changes since saving

Deliver B24 and B30, respecting Q5 and Q9. The deployable result: reopening an arrangement says when its own entities or their relationships in its direction have changed, with the count of saved entities that are gone. It says nothing after an unrelated catalog sync, and it handles a focus that has gone.

## Task 21 — Change flag and unavailable focus

- [ ] Extend `ArrangementOpenTests`. Save with direction `outgoing` and every fixture entity held, unless the case says otherwise:

  | Case | Expect on the last page |
  | --- | --- |
  | Activate `arrangement-same` | `Change = (false, 0)` |
  | Activate `arrangement-grown` (`s0 → fresh`, outgoing from a held entity) | `Change = (true, 0)` |
  | Same, but saved with direction `incoming` | `Change = (false, 0)` |
  | Activate `arrangement-shrunk` | `Change = (true, 1)` |
  | Contribute a runtime relationship `s3 → s4` | `Change = (true, 0)` |
  | Annotate `s3` | `Change = (false, 0)` |
  | A snapshot where `s3`'s label differs | `Change = (false, 0)` |
  | A snapshot without `hub` (focus) | Page one has `FocusUnavailable = true`, no entities, no cursor, and `Change = (true, 1)` |
  | Not the last page | `Change` is null |

- [ ] Implement it: the cursor carries the running unavailable count (`{ ..., gone }`). On the last page, if `gone == 0`, recompute `FingerprintAsync` over the held keys with the record's direction and compare it with the stored fingerprint. Add `ArrangementChange` and `FocusUnavailable` to the contract and regenerate the spec.
- [ ] Commit `feat: report changes to an arrangement's own entities` and push.

## Task 22 — Change notice

- [ ] In `GraphExplorerArrangementTests`:

  | Last page | Observable result |
  | --- | --- |
  | `Change = (true, 2)` | Polite status "This arrangement's entities have changed since it was saved. 2 saved entities are no longer available." |
  | `Change = (true, 0)` | "This arrangement's entities have changed since it was saved." |
  | `Change = (false, 0)` | No change text |
  | Page one `FocusUnavailable`, `canChange = true` | "This arrangement's focus is no longer available."; no `render` call with nodes; **Delete** offered |

- [ ] Implement it in `GraphExplorer`, keeping the notice until the next open, **Reload** or follow. Commit `feat: tell readers when an arrangement's entities changed` and push. This ends the increment: post the handoff and stop.
