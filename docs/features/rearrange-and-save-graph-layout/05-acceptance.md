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

### Local build — `<local-build-host>` Docker demo, 4 December 2026

Claude ran every walkthrough through its executable check. The application was built from `14da461` (which contains #346), and the harness came from this branch. Playwright was 1.63.0 with its bundled headless Chromium, at display scale 1. The standard fixture snapshot was `b8bfec86e193c1cb79acef1331d20cd16e73d8084fc05611ab2036ee698bfa65`. The measurements ran on seed 17, `135dedd8b3d2a924d17aeeb2f502a6ef9ae006cb2a5420d1dab9ba6bc6b3a6b9`, after seeds 18 and 19 were also activated, so the store held five activated snapshots. Evidence is in `fixture305/evidence` in the session scratchpad.

| Walkthrough | Behaviours | Walkthrough and executable result |
| --- | --- | --- |
| W1 [L1] | B1, B2, B5, B6 | Pass. Dragged 41, 27 graph units; held through Follow, Back, two direction changes and a saved note. A node dragged while expansion ran stayed put as the graph grew from 4 to 10 nodes. |
| W2 [L3] | B3 | Pass. Shift-click pair and a two-node box moved together; a plain drag panned. |
| W3 [L4] | B4 | Pass. Arrow and Shift+arrow moved 10 and 50 units; Move then click placed within 1 unit. |
| W4 [L7] | B7 | Pass. |
| W5 [L8] | B8–B12, B14, B28 | Pass. 8 positions recorded; list and link restored with 0 misses, centre shift 0.000, zoom change 0.000%. |
| W6 [L13] | B13, B16, B18, B28, B29 | Pass. Default, own latest and automatic all opened as B13 orders them. Marking a personal arrangement was refused with 422. |
| W7 [L15] | B15 | Pass. The page cancels `beforeunload`; headless Chromium closes without drawing its prompt. |
| W8 [L16] | B16, B17, B19 | Pass. 8 refused requests with 403, signed-out 401. |
| W9 [L20] | B20 | Pass. After **Open newer**, focus is on **Save**. |
| W10 [L30] | B22, B23, B30 | Pass. Two off-screen nodes kept the **(new)** text in the diagram's data after **Dismiss marks**, clearing when brought into view ([#357](https://github.com/jamiemitchellconsultants/division-ontology/issues/357)). |
| W11 [L24] | B24 | Pass. |
| W12 [L25] | B25, B26, B27 | Pass on the standard fixture. Q8 below covers the large fixture. |

The full run had 97 passes and one failure, E14 from #277. E14 compared the raw pan offset, which now moves because the details panel narrows the diagram. It now compares the centre point and zoom, which define the viewport (U32), and it passes with E19. The earlier explorer checks B1–B15 and E1–E19 all passed, and the cleanup removed 114 temporary records.

| Quality | Check | Result |
| --- | --- | --- |
| Q1 | Executable, three runs | Pass. Arrangement median 660, 660 and 661 ms against automatic 633, 640 and 631 ms (ratios 1.042, 1.032, 1.049). Every saved entity drawn after a median 835–845 ms. Saving 389 and 377 positions took 55 and 49 ms with five snapshots. |
| Q3 | Executable, three runs | **Fail, intermittent (accepted, #359).** Runs 1 and 2 held every node through all seven steps. In run 3, a held node (`graph#n1`) that left the graph on a direction change came back away from its held position when the direction was restored, and stayed there. W1 and W12 passed. |
| Q4 | Executable, three runs | Pass. Longest drag gap 29–30 ms against 200 ms. |
| Q5 | Executable | Pass. Four axe scans with no WCAG 2.2 AA violations, keyboard routes, focus kept, polite live regions. The VoiceOver listening pass is not done yet. |
| Q6 | Executable [L16, L8] | Pass. |
| Q7 | Executable | Pass. Reopened unchanged at version 1 after restarting db, api and web. |
| Q8 | Executable, three runs | **Fail, intermittent (accepted, #359).** Run 1 passed every step. Run 2: after **Restore** at 1280 × 800, the graph point at the centre moved 53.7 px, half the drop in diagram size. Run 3: after resizing back to 1280 × 800 while maximised, it moved 459.7 px. Sizes always fitted within 1 px and 500 ms. Twenty Maximise and Restore cycles on the standard fixture kept the centre exactly. |
| Q9 | Executable | Pass. 12 checks of 353–389 held entities, normal and maximised, centre shift 0.000 units; standard fixture by list, link and entity also 0.000. |

### Deployed — home lab, 4 December 2026

Jamie published the workspace images for `14da461` and redeployed the home lab from `7e3a56a`, which is kept as the rollback point. The deployment verified healthy and reachable over HTTPS, with the standard snapshot `5ba1cdfd4dbd15574d6f5d20df31a47d0f52a4cd206bf12ffca9727bc035113d` active. Jamie then ran `issue-305-acceptance.ps1` on `<home-lab-host>`, and the harness drove every walkthrough through its executable check, as on the Mac. Evidence is in `<acceptance-root>\division-277-acceptance` on `<home-lab-host>`.

| Run | Evidence | Result |
| --- | --- | --- |
| Full regression | `graph-regression-1f40f438-93c8-40eb-81be-2f0f5ad1b5a4` | Every #305 case passed except L3.3, and all earlier explorer checks passed except B15.2. Both failures were in the harness. L3.3 found fewer than two whole nodes in view at the home lab's diagram size, and B15.2's reader token expired in the longer run. |
| Re-run of L3 and B15 (with B12 and B13) after the harness fixes | `graph-regression-bbb0e7a8-3d76-4d71-b75e-92e955b90575` | Pass, including L3.3 (two boxed nodes moved together) and B15.2. Cleanup removed 107 records. |
| Q7 save, restart of db, api and web, Q7 check | `graph-regression-c862eb6d-…`, `graph-regression-e07bb7b6-…` | Pass. 12 positions reopened unchanged at version 1. |

So W1–W12 passed in the deployed environment, with the same observations as locally: focus lands on **Save** after **Open newer**, two off-screen nodes keep the **(new)** text until brought into view (#357), and the picker names the saver by subject ID (#358). Q5's axe scans found no violations, and Q6's refusals matched (8 × 403, signed-out 401). The unthrottled search entry drew in 233 ms and stopped in 675 ms.

The large-fixture measurements in the first run did not start. The fixture generator printed nothing on Windows: its main-module check compared a `file:` URL built from a Windows path. Once that was fixed, the re-run built seeds 18 and 19 on `<home-lab-host>`, with the same digests as on the Mac. It activated them and then seed 17, measured, and activated the standard snapshot again. Evidence is in `<acceptance-root>\division-305-large\graph-regression-a99c0459-c7c0-4a15-b759-4c6e65473062`.

| Quality | Result |
| --- | --- |
| Q1 | Pass. Arrangement median 1,115 ms against automatic 1,078 ms (ratio 1.034). Saving 373 positions took 88 ms with the seed 17, 18 and 19 snapshots in the store. Every saved entity drawn after a median 1,382 ms. |
| Q3 | **Fail (accepted, #359).** Same as local run 3. The held node `graph#n1` left the graph on the direction change, came back away from its held position when the direction was restored, and stayed there through the follow, the second direction change and the reloading Back. The other two held nodes stayed put. |
| Q4 | Pass. Longest drag gap 39 ms against 200 ms, with expansion running at the first drag. The cap sample's longest pan or zoom gap was 104 ms. |
| Q8 | Pass on this run. Every step fitted within 1 px in 100–284 ms and kept the centre. It stays open because of the intermittent local misses. |
| Q9 | Pass. 12 checks of 373 held entities, normal and maximised, centre shift 0.000 units. |

### Outcome

Every behaviour walkthrough and its executable check passed in both environments. Q1, Q4, Q5 (automated), Q6, Q7 and Q9 passed in both. Q3 failed in two of four large-fixture runs: a held entity that drops out on a direction change can return away from its held position (B6). Q8 failed in two of three local runs and passed on the home lab: the graph point at the centre can move after **Restore** or a resize while maximised (B26, B27). Both are open findings: it is not yet established whether the cause is in the build or in the measurement harness.

### Completion decision

On 4 December 2026, Jamie accepted the intermittent Q3 and Q8 misses as a known limitation, so they do not block the User phase. Whether the cause is the build or the measurement checks is not yet established. [#359](https://github.com/jamiemitchellconsultants/division-ontology/issues/359) tracks them, to pick up if they become significant. Jamie also accepted the picker naming the saver by subject ID ([#358](https://github.com/jamiemitchellconsultants/division-ontology/issues/358)). The VoiceOver listening pass for Q5 is optional and not done. Jamie approved the executable acceptance tests (L1–L30, Q5, Q7 and the `--measure` checks) on 4 December 2026. The VoiceOver listening pass for Q5 is still to do.
