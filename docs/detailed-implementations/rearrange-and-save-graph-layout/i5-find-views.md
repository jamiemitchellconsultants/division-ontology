---
feature: 305
slug: rearrange-and-save-graph-layout
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# 5. Find views

Deliver B11, B13 and B28, respecting Q1, Q5 and Q6. The deployable result: opening an entity shows the reader's own latest view, then the default, then automatic placement. A view picker that is always visible switches between them, and a list page finds arrangements across every focus.

## Task 18 — List and open for an entity

- [ ] Extend `ArrangementStoreTests` and `ArrangementApiTests`:

  | Case | Expect |
  | --- | --- |
  | Reader A has personal P1 (`hub`); reader B has personal P2 (`hub`); manager shared S1 (`hub`, default) and S2 (`s0`) | A's list is S1, P1, S2 (default, own newest first, other shared by name); P2 is absent |
  | `q=team` matching S2's name; `q=s0` matching S2's focus label | Only S2 |
  | `focus=<hub encoded>` | S1, P1 |
  | `limit=0` or `limit=101` | `invalidLimit` |
  | A: `OpenForEntity(hub)` | `Chosen = P1`; `Views` = [S1, P1]; page one is P1's |
  | A saves P3 (`hub`) later | `Chosen = P3` |
  | C (no own arrangement): `OpenForEntity(hub)` | `Chosen = S1` |
  | `OpenForEntity(s7)` | `Chosen = null`, empty entities, `Views` empty |

- [ ] Implement `ListAsync(Actor viewer, string? q, PublishedKey? focus, string? cursor, int limit, CancellationToken token)` with keyset cursors in the `AssessmentStore.ListAsync` style, and `OpenForEntityAsync(Actor viewer, bool canManage, PublishedKey focus, CancellationToken token)`. Resolve `FocusLabel` and `FocusAvailable` with `ContributionStore.ResolveEndpointAsync`, and fall back to the key's identifier when it doesn't resolve. Add `Views` and `Chosen` to `ArrangementOpenPage` as nullable trailing properties. Add the routes, examples and spec.
- [ ] Commit `feat: list arrangements and choose one for an entity` and push.

## Task 19 — Open an entity on its best view

- [ ] In `GraphExplorerArrangementTests`:

  | Setup and action | Observable result |
  | --- | --- |
  | Open-for-entity answers `Chosen = null` | Exactly one traversal is used to draw; no `held` entries; the picker says "Automatic placement" |
  | Answers `Chosen = P1` with page one | P1 opens (held and view as Task 12); the traversal's result isn't merged, even if it arrives later |
  | P1's direction is `incoming`, the traversal was `both` | The exploration's direction is `incoming` |
  | Follow `s0` | `GET api/arrangements?focus=<s0>` is requested; the layout memory is unchanged; no open request |
  | Open-for-entity fails with 503 | The traversal result is used, and a status says views couldn't be loaded |

- [ ] Implement it in `GraphExplorer.Read` for `ReadKind.First`: start both tasks, await the open first, then either use the traversal or cancel it. Record `metrics.open` at navigation as today, so Q1 compares like with like.
- [ ] Commit `feat: open an entity on its best arrangement` and push.

## Task 20 — View picker and arrangements list

- [ ] Add `runtime/RuntimeKnowledge.Tests/ViewPickerTests.cs`:

  | Setup and action | Observable result |
  | --- | --- |
  | Views [S1 default, P1, S2-other-focus filtered out], P1 open | Button text "P1 · 2 views"; list items in order S1, P1, **Automatic placement**; P1 has `aria-current="true"`; S1 shows "Default" and "Shared", with last saver and time |
  | Press Enter on S1 | `OnChoose` invoked with S1's id once |
  | Choose **Automatic placement** | `OnAutomatic` invoked |
  | Picker inside a maximised explorer | Still rendered |
  | `Arrangements` page with `q` typed "team" | `GET api/arrangements?q=team`; rows link to `graph/arrangement/<id>`; a row with `FocusAvailable = false` shows "Focus unavailable" |

- [ ] Implement `ViewPicker.razor` as a `<details>` disclosure with a `<ul role="list">` of buttons, and `Pages/Arrangements.razor` at `/graph/arrangements` with a debounced (300 ms) search input and **Load more** for the cursor. Add an "Arrangements" link to `WorkspaceLayout.razor`'s navigation. In the explorer, choosing automatic placement calls `memory.Replace([])` and `Read(First)` without an open request.
- [ ] Commit `feat: add the view picker and arrangements list` and push. This ends the increment: post the handoff and stop.
