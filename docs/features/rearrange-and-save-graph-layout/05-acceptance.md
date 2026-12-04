---
feature: 305
slug: rearrange-and-save-graph-layout
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Rearrange and save graph layout acceptance

[Feature #305](https://github.com/jamiemitchellconsultants/division-ontology/issues/305) · [User Docs & acceptance #311](https://github.com/jamiemitchellconsultants/division-ontology/issues/311) · [Runbook](05-runbook.md) · [User guide](05-user-guide.md)

Each walkthrough below is a numbered script with its expected results. Its executable check, named in brackets, automates the same steps in the browser regression (`deploy/workspace/graph-regression/arrangements.mjs`, run by `run.mjs` and the [runbook](05-runbook.md#operate) commands). The standard Order Fulfilment fixture is used throughout. Sign in as the fixture reader unless a step names the manager. `<run>` is a fresh tag for each attempt.

## Behaviour walkthroughs

### W1 — Move and hold (B1, B2, B5, B6) [L1]

1. Open **Warehouse fulfilment · fixture/warehouse** in **Both**. Click a neighbour without moving the mouse. *Its details open and nothing moves. **Reset layout** is not offered.*
2. Drag that neighbour about 90 px right and 60 px down, then let go. *It stays where dropped and its relationships follow. Nothing else moves. The focus and view are unchanged, and **Reset layout** appears.*
3. Select another neighbour, choose **Follow**, then **Back**. *The moved entity is where you left it both times.*
4. Change **Direction** to **Outgoing**, then back to **Both**. *The moved entity returns to its place, and the view is unchanged.*
5. As the manager, move a neighbour, then **Inspect focus** → **Add note** → **Add annotation**. *After **Change saved.** the explorer restarts, and the moved entity stays put.*
6. Open **Accounting · fixture/accounting** with a slow network, and drag a neighbour while the status says **Filling in the graph…**. *When expansion finishes, the dragged entity is exactly where it was dropped and no other drawn entity has moved.*

### W2 — Move several (B3) [L3]

1. On **Warehouse fulfilment**, click one neighbour, shift-click another, then drag the first. *Both move by the same amount.*
2. Drag empty canvas without Shift. *The view pans and no entity moves.*
3. Hold Shift and drag a box wholly around two entities, then drag one of them. *Exactly the boxed entities move together.*

### W3 — Move without dragging (B4) [L4]

1. Select a neighbour, put focus on the graph and press Right, then Shift+Down. *It moves 10 graph units right, then 50 down, and **Reset layout** appears.*
2. Choose **Move** in its details. *The status says **Click where to put …**.* Click empty canvas. *The entity is placed at the clicked point.*

### W4 — Reset and undo (B7) [L7]

1. Move a neighbour and choose **Reset layout**. *You are asked about the unheld positions (B15).* Choose **Discard**. *Nothing is held, and automatic placement puts it elsewhere.*
2. Choose **Undo reset**. *It returns to where you moved it, and **Undo reset** goes.*
3. Reset again, then move any entity. *Undo reset is withdrawn.*

### W5 — Save, rename, list, link and delete (B8–B12, B14, B28) [L8]

1. Open **Ecommerce · fixture/ecommerce**. *The picker says **Automatic placement · 0 views**.*
2. Move a neighbour, choose **Save as** and name it `acceptance-<run>-mine`. *The status says **Saved “acceptance-<run>-mine”.**, the picker names it with **1 view**, and the saved record holds every drawn entity, the view and the direction.*
3. **Save as** again with the same name in capitals. *The dialog says you already have an arrangement with that name and offers **Pick another name** and **Replace**.* Clear the name and try to save. *Nothing is saved.* Cancel.
4. Move the neighbour again. *Unsaved changes appears.* Choose **Save**. *It saves as version 2 with the same name and link, and **Unsaved changes** goes.*
5. **Rename** to `acceptance-<run>-renamed`. *The status says **Renamed to …**.* **Copy link**. *The clipboard holds `/graph/arrangement/<id>` on the workspace origin.*
6. Open **Arrangements**. *The row shows the name, **Ecommerce · fixture/ecommerce**, **Personal** and when it was saved. Filtering by a non-matching word empties the list, and filtering by the name finds it.* The manager's list does not show it.
7. Make the window smaller and open it from the list. *Every saved entity is within 1 graph unit of its saved position, the centre is within 1 unit, and the zoom within 1%.*
8. As the manager, at another window size, open the link. *Same fidelity. **Save**, **Rename** and **Delete** are not offered, and **Save as** is.*
9. Open the link signed out. *You are asked to sign in.*
10. As the reader, open it and **Delete** → **Delete arrangement**. *The status says **Deleted “…”.** and the graph is unchanged.* Open the link again. *It says **This arrangement no longer exists.** and offers **Back to search**, with no graph.*

### W6 — Best view, picker and defaults (B13, B16, B18, B28, B29) [L13]

1. As the manager, open **Accounting · fixture/accounting**, move a neighbour, **Save as shared** `acceptance-<run>-shared` and **Mark as default**. *The status says it is the default for Accounting · fixture/accounting.* Move again and **Save as shared** `acceptance-<run>-other`.
2. As the reader, open Accounting from its entity link. *The default opens at its saved positions. The picker says **acceptance-<run>-shared · 2 views · new or changed**, and lists the default (marked **Default**), the other shared view (marked **New or changed**), then **Automatic placement**.*
3. Choose the other shared view. *It opens and its mark goes.*
4. Move a neighbour and **Save as** `acceptance-<run>-own`. Open Accounting from its entity link again. *Your own arrangement opens, and the picker lists the default, yours, the other shared view and **Automatic placement**. Choosing **Automatic placement** switches in one choice.*
5. Open Accounting again, select a neighbour and **Follow**. *No arrangement opens: yours stays open with **Unsaved changes**, and the picker counts the new focus's views.*
6. As the manager, open the other shared view and **Mark as default**. *It replaces the first default, which stays shared.* **Clear default**. *The status says it is no longer the default, and the entity has none.* Ask the API to mark the reader's personal arrangement. *Refused: only a shared arrangement can be a default.*
7. Mark it again, follow a neighbour and **Save**. *A dialog warns **This will stop being the default for Accounting · fixture/accounting.** After **Save arrangement**, the entity has no default.*

### W7 — Unsaved changes (B15) [L15]

1. Open **Warehouse service**, **Save as** `acceptance-<run>-unsaved`, then move a neighbour. *Unsaved changes appears.*
2. Choose **Automatic placement** in the picker. *The dialog offers **Save**, **Save as**, **Discard** and **Cancel**.* Cancel. *Nothing changes.*
3. Choose **Reset layout**, then Cancel. Choose **History** in the navigation, then Cancel. *Each asks first, and your positions stay.*
4. Close or reload the tab. *The page asks the browser to confirm leaving.*
5. In a fresh window, move a neighbour, choose **Automatic placement** and **Discard**. *Automatic placement opens.*

### W8 — Sharing and permissions (B16, B17, B19) [L16]

1. As the reader, open **Storefront API**. *Save as is offered, but Save as shared is not.* Save a personal arrangement. *No default marking is offered.*
2. As the manager, **Save as shared** `acceptance-<run>-team`, then try **Save as shared** with the same name in capitals. *The dialog says a shared arrangement already has that name.*
3. As the reader, open the shared arrangement. *Only **Save as** is offered.* The reader's list shows it.
4. Send each refused request directly to the API: a reader saving, renaming, deleting or marking the shared arrangement, or creating a shared one, and the manager saving, renaming or deleting the reader's personal one. *Each is refused with 403 and nothing changes. A signed-out request gets 401. The stored positions hold keys and coordinates only.*
5. As the manager, move a neighbour on the shared arrangement and **Save** while the request carries a reader's token. *The status says you can't change it and to use Save as. Your moves stay.*
6. As the manager, rename, save and delete the shared arrangement. *Each succeeds.*

### W9 — Saved elsewhere first (B20) [L20]

1. As the manager, open a shared arrangement in two windows. Move and **Save** in the second, then move and **Save** in the first. *The first is refused: **This arrangement has changed since you opened it.**, with **Save as**, **Open newer** and **Replace**.*
2. Choose **Open newer**. *The second window's layout opens.*
3. Repeat, and choose **Replace**. *It asks again.* Confirm. *Your layout is saved.*
4. Repeat from the other window, and choose **Save as** with a new name. *A copy is saved.*

### W10 — After the graph changes (B22, B23, B30) [L30]

1. Open **Order processing** in **Both** and **Save as**. As the manager, add a note to **Storefront API**. Reopen the arrangement. *No change notice, and every saved entity is in place.*
2. As the manager, add a relationship from **Storefront API** to **External bank**. Reopen the arrangement. *It says **This arrangement's entities have changed since it was saved.** Saved entities stay in place. External bank is placed around them and labelled **(new)**, with **Dismiss marks**.* Choose **Dismiss marks**. *The marks go.*
3. Open an arrangement holding a saved entity that is not in the snapshot. *The notice adds **1 saved entity is no longer available.**, the entity is not drawn, and the arrangement is unchanged.*
4. Open an arrangement holding both **Accounting** entities (fixture/accounting and fixture/warehouse) at different positions. *Each is at its own saved position.*

### W11 — Focus unavailable (B24) [L24]

1. Open an arrangement whose focus is not in the snapshot. *It says **This arrangement's focus is no longer available.**, draws no graph, and the picker still names it.*
2. Open **Arrangements**. *Its row says **Focus unavailable**.*
3. Open it and **Delete**. *It is deleted and **Back to search** is offered.*

### W12 — Maximise (B25, B26, B27) [L25]

1. At 1280 × 800, open **Warehouse fulfilment**, move and select a neighbour, and scroll the page down a little. Choose **Maximise**. *The graph fills the window with the direction, view picker, Save as, expansion status, details panel and **Restore** inside it. The centre, zoom and every position are unchanged, and nothing already loaded is fetched again.*
2. Resize the window to 960 × 700. *It keeps filling the window with the same centre.*
3. Open the view picker and press Escape. *The picker closes and the graph stays maximised.* Press Escape again. *The page returns, scrolled as before, with focus on **Maximise** and the layout unchanged.*
4. Leave and open the graph again. *It starts in the normal layout.*

## Quality checks

| Id | Check | Kind | Expected |
| --- | --- | --- | --- |
| Q1 | Open a saved arrangement of the seed 17 entry entity by link five times, and its automatic first view five times, after save on a store holding several large snapshots [`--measure`] | Executable | Arrangement median no more than 10% over automatic. Time until every saved entity is drawn reported. |
| Q3 | Record held positions before and after expansion, follow, Back, direction changes, a Back that reloads, Maximise, each resize and Restore on seed 17 [`--measure`]. W1 adds a saved contribution and W12 the standard fixture. | Executable | No held entity moves. |
| Q4 | Drag nodes on seed 17 at the cap while expansion runs [`--measure`] | Executable | Longest pointer-to-frame gap ≤ 200 ms. |
| Q5 | Keyboard route through the picker, Save as, a keyboard move, the unsaved dialog and Maximise; live regions; axe WCAG 2.2 AA scan of the picker, name dialog, unsaved dialog and maximised frame [Q5] | Executable | Every action works from the keyboard, focus is never lost, announcements are polite live regions, no violations. |
| Q5 | Screen reader: listen with VoiceOver to the open view, a save, Unsaved changes, the change notice, and entering and leaving Maximise, and check where focus lands after **Open newer** | Scripted inspection | Each is announced once. Focus lands on a control in the explorer. |
| Q6 | Server refusals and stored fields [L16], unlisted personal arrangements [L8], actor and time on records [L16, L8] | Executable | 403 for every refused change, 401 signed out, keys and coordinates only, owner and last saver recorded. |
| Q7 | Save, restart db, api and web, then reopen with a fresh sign-in [Q7SAVE, Q7CHECK] | Executable | Reopens unchanged, same version. |
| Q8 | Maximise, Restore and resize at 1280 × 800 and 375 × 812 on seed 17 [`--measure`] | Executable | Within 500 ms, the area is within 1 px of its target and the centre moves ≤ 1 px. |
| Q9 | Fidelity by list and link at other window sizes [L8], by entity [L13], and on seed 17 normal and maximised after expansion stops [`--measure`] | Executable | Positions and centre within 1 graph unit, zoom within 1%. |

## Results

To be recorded after the runs.
