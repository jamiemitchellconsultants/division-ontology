---
feature: 277
slug: incremental-graph-expansion
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Incremental graph expansion acceptance

[User phase #283](https://github.com/jamiemitchellconsultants/division-ontology/issues/283) · [Runbook](05-runbook.md) · [User guide](05-user-guide.md)

Run the walkthroughs first on the disposable Mac Docker build and then on the home lab at `https://division.tqaentry.com`. Use the retained Order Fulfilment fixture for the reader walkthroughs and the seed 17 large graph for area, cap and responsiveness checks. The regression runner drives repeatable browser steps and records failures in `run.json`. Record the operator and date for each environment and reviewer for steps requiring human judgement.

## Behaviour walkthroughs and executable checks

1. **B1, B2, B3 — Open and wait.** Search for **Order processing** and choose its graph link. Expect that entity in focus with its direct neighbours while the status says **Filling in the graph…**. Leave the controls alone. Expect more hops to arrive, nearest first, followed by a stop reason. Repeat from the entity page. Change between **Incoming**, **Outgoing**, and **Both** and confirm the added hops respect the selected direction. **Executable checks** use browser E1 and the existing navigation cases, plus `GraphExplorerExpansionTests` and `GraphExpansionSchedulerTests` for first-page order, direction and status transitions.
2. **B4 — Keep your place.** Observe a first-page node while more nodes arrive. Expect the node and viewport to hold their positions and new nodes to appear beside connected nodes. **Executable checks** use browser E4 and the large-fixture comparison of recorded coordinates.
3. **B18 — Stop when covered.** On the large fixture, wait at the initial narrow view. Expect **The visible area is loaded** and every loaded node inside the three-by-three expansion area to be expanded, busy, or failed. On the small graph, expect the reachable stop when no further node is available. **Executable checks** use E1, the Covered sample in `--measure`, and the scheduler's reachability and coverage cases.
4. **B6 — Zoom out.** After a covered stop, zoom out until a previously unexpanded node is inside the expansion area. Expect additional requests and another stop. **Executable check** E6 records the new requests and verifies the exposed node is requested once.
5. **B7 — Pan and pause.** Drag toward the graph edge, keep dragging, then release and wait. Expect expansion to resume after settling and request the newly exposed node once. **Executable check** E7 records request timing and counts.
6. **B8 — Revisit.** Zoom in and pan back to previously covered territory. Expect the loaded nodes to remain in place and no repeat requests. **Executable checks** E8 and E19 compare requests and view state.
7. **B9 — Page a busy node.** Open Ecommerce Order with the fixture's temporary busy-node relationships. Expect a **+** badge at the top right of the node and no automatic continuation. Activate the badge. Expect the next page for that node with focus and viewport preserved. **Executable check** E9 watches the initial and continuation requests.
8. **B10 — Reach the cap.** Pan and zoom on the large graph until the cap status appears. Expect further movement to start no new requests. Inspect or follow a loaded node, then change direction or reload and expect a fresh view. **Executable checks** use the CapReached sample and the scheduler cap and in-flight page tests.
9. **B11 — Read wide labels.** On the standard fixture, zoom out until small labels disappear, then zoom in until they return. Expect a node to remain selectable at the low zoom and the focus connections to remain readable in the neighbour list. Repeat at display scale 2. **Executable check** E11 compares rendered label pixels and checks canvas selection and keyboard neighbour inspection.
10. **B12 — Retry or reload.** With a controlled temporary failure on an expansion request, expect the loaded graph to stay and **Retry** to resume. With a changed snapshot or stale continuation, expect the out-of-date message and **Reload** to open the same focus afresh. **Executable checks** use E12 for an automatic-hop retry, the original explorer’s B10 for a live stale cursor, and `GraphExplorerExpansionTests` for snapshot changes.
11. **B19 — Follow and return.** Follow three nodes. Expect each to become the focus and expansion to continue around it. Use **Back** three times. Expect focus, viewport and selection to restore without a new traversal. Follow again and change direction, then use **Back**. Expect the earlier direction and focus to reload and the workspace to explain it. **Executable check** E19 waits for each followed view to settle before counting Back requests.
12. **B14 — Inspect in place.** Select a drawn node and then a relationship. Expect the correct details, the same focus and viewport, and the same loaded graph. **Executable checks** E14 and the component edge-selection test cover the two selections.
13. **B15 — Compare false clicks.** Run the four frozen Order Fulfilment tasks and compare with `false-click-baseline.json` from pre-feature revision `27146782b6aa63c2291f06ce26bff597e6490c26`. Expect every target to be reached. Record follows and Back presses above the shortest path and the difference from the baseline for each task. **Executable check** `--false-clicks` verifies the task and snapshot digests, target and counts.
14. **B16 — Find by eye.** Have a business reader and a technical reader each start at the search result in their selected task and find a target two or three hops away by label and source. Zoom to it and open its details. Expect the right source and entity without following intermediate nodes. **Executable check** the wide-view task runner pans and zooms to each target, opens details and records the destination and navigation counts. Record the human readers separately.
15. **B17 — Use the keyboard.** Open **Neighbour list** with Tab and Enter. Expect only the focus's direct connections. Use the keyboard to inspect one, follow it and return with **Back**. **Executable check** E17 drives the keyboard route.

## Quality checks

| ID | Walkthrough or executable check | Evidence |
| --- | --- | --- |
| Q1 | Open the graph from the **Order processing** search result. Record first draw and expansion stop from the navigation mark. Record the large-fixture entry samples separately. Report elapsed times and node counts to #289. | Search-entry timings and `expansion-report.json`. |
| Q2 | Pan and zoom during expansion on the large graph. The longest input-to-drawn-frame gap must be 500 ms or less. | CapReached gesture count and longest gap. |
| Q9 | Inspect the Covered stop. Expect zero unexpanded loaded nodes in the area. Report occupied cells out of nine. | Covered sample. |
| Q10 | Watch the cap crossing and let in-flight pages finish. Expect the full responses already in flight, followed by zero further automatic requests. Record final count and browser heap. | CapReached sample and scheduler's controlled cap case. |
| Q5 | Compare the four fixed tasks and their digests. Expect business and technical tasks with both two- and three-hop targets and every target reached. | `false-clicks-wide.json` and the committed baseline. |
| Q6 | Compare first-page positions before and after expansion. Expect identical model positions. | E4 and Covered sample. |
| Q7 | With the screen reader active, open the explorer, tab through its controls and listen to the filling, cap, retry and reload states. Expect the messages to be announced and the keyboard actions to work. | Screen reader and browser versions, announcement notes, and E17 keyboard result. |
| Q8 | Sign in as the fixture reader, open available connections, and check that unavailable endpoints are omitted. Leave the explorer and reopen it. Expect a fresh first-page read. | Browser navigation and permission results, the E1 request flags, and the reopen observation. |

## Results

Codex ran the scripted browser walkthroughs and automated checks on the Mac on 2 December 2026. The full local browser regression passed all 62 checks. The home lab was deployed and verified healthy on the same date. Jamie ran the deployed browser regression on 2 December 2026. All 63 checks passed. The deployed responsiveness check Q2 failed at 702 ms against the 500 ms limit. On 2 December 2026, Jamie deferred the responsiveness investigation and directed the remaining User acceptance to continue. Jamie completed both visual walkthroughs in each environment and approved the executable-test coverage. Jamie deferred the manual VoiceOver check. [User acceptance PR](https://github.com/jamiemitchellconsultants/division-ontology/pull/302)

On 3 December 2026 the home lab was redeployed at `7e3a56a94d88d00aeee39c1f2489f89b036056c0`, which includes the Q2 build amendment from [#282](https://github.com/jamiemitchellconsultants/division-ontology/issues/282). Jamie ran the large-fixture measurement again on `<home-lab-host>`. Q2 passed with a longest input-to-frame gap of 106 ms. [Build amendment PR](https://github.com/jamiemitchellconsultants/division-ontology/pull/317)

### Completion decision

On 2 December 2026, Jamie directed the User phase to close with two exceptions. Deployed Q2 failed at 702 ms against the 500 ms limit and the investigation was deferred. The manual VoiceOver listening check was deferred after the automated live-region and keyboard checks passed. The deployed pass checkbox records the unmet criterion. The 500 ms limit remains in force, and Build #282 retains the responsiveness investigation.

On 3 December 2026 the Q2 exception was cleared. The deployed rerun at `7e3a56a` measured 106 ms, within the 500 ms limit. The VoiceOver listening walkthrough is the only remaining exception, so the deployed pass checkbox stays unticked until it is done. [User checklist #283](https://github.com/jamiemitchellconsultants/division-ontology/issues/283) · [Build #282](https://github.com/jamiemitchellconsultants/division-ontology/issues/282)

| Environment | Revision | Standard fixture | Reference large fixture |
| --- | --- | --- | --- |
| Mac Docker demo | `53bb1eac1ba3d2b6c91554d41221fcda43ac220c` | `5ba1cdfd4dbd15574d6f5d20df31a47d0f52a4cd206bf12ffca9727bc035113d` | Seed 17, `135dedd8b3d2a924d17aeeb2f502a6ef9ae006cb2a5420d1dab9ba6bc6b3a6b9` |
| Windows home lab | `53bb1eac1ba3d2b6c91554d41221fcda43ac220c` | Same digest, deployed and active | Same digest, indexed and available for acceptance |
| Windows home lab, Q2 rerun on 3 December | `7e3a56a94d88d00aeee39c1f2489f89b036056c0` | Same digest, restored and active after the run | Same digest, activated for the measurement only |

### Evidence and runtime pins

The installed application revision is in the table above. The separate browser harness is in [PR #302](https://github.com/jamiemitchellconsultants/division-ontology/pull/302). The runs used Playwright 1.63.0 and Chromium 153.0.8010.12. Browser contexts used display scale 1, with E11 repeated at scale 2. The graph cap was 1,500 and expansion concurrency was 4.

| Run | Web image digest | Retained evidence directory |
| --- | --- | --- |
| Mac standard browser and false-click runs | Local image manifest `sha256:94021b3f0b3ff74bf538c1562777279bc551ac85340054daa251a5dd6d8bdd35` | `$TMPDIR/issue-277-acceptance-evidence/evidence` on the Mac |
| Mac large-fixture runs | Local image indexes `sha256:9a161621d87b7f5b3d7f5ea53df230ccaea78b79d492c90fa2ec65ba4235bff5` and `sha256:e1b3ec24d2a1699a927f5cd80f0ef470945efbee5c0f5810f30c7ea2f035de29` | Same Mac evidence directory |
| Home lab | Deployed web image `sha256:9226d50108327583fc164e950944d0b4cd3ddef78260af2c20285c322b70a138` | `<acceptance-root>\division-277-acceptance` on `<home-lab-host>` |
| Home lab Q2 rerun, 3 December | Deployed web image `sha256:a18199cbc8745e33650b6fb323b043a6aeaea53b57205ed7f2b37fe99d24d7e9` | `<acceptance-root>\division-277-acceptance\graph-regression-3b111ac2-584c-4592-9d25-11fe2ee05bed` on `<home-lab-host>` |

### Local browser checks

| Behaviour | Automated local walkthrough and executable check |
| --- | --- |
| B1, B2, B3 | E1 displayed the first page, sent two background one-hop requests and reported Covered. The status exposed a polite live region. |
| B4 | E4 confirmed first-page node positions were unchanged. |
| B6, B7, B8 | E6 and E7 requested newly exposed nodes once. E8 kept all 103 positions and did not repeat requests when revisiting. |
| B9 | E9 made one continuation request on badge activation with the original focus and viewport. |
| B10, B18 | The large-fixture samples reached Covered and CapReached. See the measurements below. |
| B11 | E11 at 1× and 2× display scale found zero label pixels at zoom 0.41, labels returned at 0.60, and a node remained selectable at zoom 0.08. |
| B12 | E12 retried a failed automatic hop and preserved drawn positions. The existing B10 stale-cursor case kept the first page and reloaded at the same focus. |
| B14, B17 | E14 preserved focus, footprint and request count on selection. E17 followed and returned with the keyboard. |
| B15, B16 | After moving its pan gesture to the canvas background, the runner reached all four frozen targets with zero follows and zero Back actions. All four excess-count differences were zero. Jamie completed the two visual walkthroughs below. |
| B19 | E19 twice observed zero requests on three Back actions and a reload notice when returning after a direction change. |

### Local measurements

| Sample | First view | Expansion stop | Nodes at stop |
| --- | ---: | ---: | ---: |
| Q1, chose **Order processing** in the Order Fulfilment search results, focused run | 159 ms | 244 ms | 4 |
| Q1, chose the same search result, full browser run | 152 ms | 247 ms | 4 |
| Q9 and Q6, seed 17 direct entry at 900 × 700 | 525 ms | 2,395 ms | 345 |
| Q2 and Q10, seed 17 direct entry at 1,440 × 1,000 with pan and zoom | 432 ms | 43,574 ms | 1,509 |

The cap sample recorded 27 gestures, 26 during expansion. The longest input-to-frame gap was 263.5 ms, within the 500 ms limit. The browser heap was 67 MiB. No automatic requests started after the cap. The polling sample first observed the crossing at 1,509 nodes with zero requests still in flight. The controlled scheduler test exercises keeping full in-flight pages.

The Covered sample occupied nine of nine cells with zero unexpanded nodes in the area and five unchanged first-page positions. The large measurements used the earlier Mac demo with the exact fixture already indexed and the web image rebuilt from the pinned revision. [Timing evidence posted to #289](https://github.com/jamiemitchellconsultants/division-ontology/issues/289#issuecomment-7355873485)

With the settings check routed through the browser, a second Mac run drew the Covered sample in 388 ms and stopped in 1,968 ms at 353 nodes. Its cap sample drew in 392 ms and stopped in 27,675 ms at 1,513 nodes with a 255.8 ms longest frame gap and no subsequent traversal requests.

Q5 uses the baseline fixed to the same snapshot and task digest. Q7's automated live-region and keyboard checks ran locally. Jamie deferred the screen reader listening walkthrough. Q8 passed the local reader permission and unavailable-endpoint checks. Browser B1.2 left the first graph and opened another graph from its entity page. It verified a fresh traversal against the pinned snapshot in both environments. The fixtures' four source checkouts and seven Turtle hashes were unchanged.

### Deployed browser checks

The standard run passed E11 at 1× and 2× display scale, E12 retry, E19 Back with zero requests, and all the original explorer regressions. It removed all 111 test records and verified the standard fixture and source hashes afterwards. The unthrottled Q1 search sample drew in 204 ms and stopped in 326 ms with four nodes.

The first false-click comparison stopped because Windows changed the frozen task bytes to CRLF. The harness now preserves the committed LF bytes. The first large-fixture run verified its live snapshot and revision, then failed to reach the settings through system DNS. The harness now fetches settings through the same browser origin as the pinned ingress. The rerun reached all four frozen targets with zero follows and zero Back actions. All excess-count differences from the baseline were zero. The standard snapshot was restored after each large-fixture run.

### Deployed measurements

| Sample | First view | Expansion stop | Nodes at stop |
| --- | ---: | ---: | ---: |
| Q1, chose **Order processing** in the Order Fulfilment search results | 204 ms | 326 ms | 4 |
| Q9 and Q6, seed 17 direct entry at 900 × 700 | 668 ms | 4,093 ms | 345 |
| Q2 and Q10, seed 17 direct entry at 1,440 × 1,000 with pan and zoom | 648 ms | 150,208 ms | 1,597 |
| Q9 and Q6 rerun at `7e3a56a`, 3 December | 765 ms | 2,287 ms | 345 |
| Q2 and Q10 rerun at `7e3a56a`, 3 December | 663 ms | 11,816 ms | 1,513 |

On 2 December, Q2 failed. The longest input-to-frame gap was 702 ms over 42 gestures, 40 during expansion. The Covered sample occupied nine of nine cells, had zero unexpanded nodes in the area and kept all five first-page positions. The cap sample reported 43.6 MiB of browser heap and no subsequent automatic requests. Polling first observed the crossing at 1,597 nodes with zero requests still in flight. The evidence records end-to-end browser responsiveness. Traversal, layout and rendering contributions to the delay are unmeasured. [Deployed timing evidence on #289](https://github.com/jamiemitchellconsultants/division-ontology/issues/289#issuecomment-7356251217)

The 3 December rerun at `7e3a56a` passed Q2. The longest input-to-frame gap was 106 ms over 18 gestures, 13 during expansion. Expansion was about 13 times faster, so there were fewer gestures than on 2 December. The run recorded long animation frames of 100 ms or more: there were two, of 171 ms and 110 ms, both during application start-up and none during expansion. The cap sample reported 29 MiB of browser heap and no subsequent automatic requests. The Covered sample occupied nine of nine cells, and its first-page positions were stable. The run's own preflight confirmed the seed 17 snapshot and the deployed revision, and the standard snapshot was restored afterwards. [Q2 diagnosis and build amendment](https://github.com/jamiemitchellconsultants/division-ontology/pull/317)

### False-click comparison (B15 and Q5)

Each row gives the Follow presses, Back presses, and excess actions. The excess difference is the wide-view excess minus the baseline excess. The Mac and home-lab runs produced identical counts and reached every target.

| Frozen task | Baseline Follow / Back / excess | Mac wide Follow / Back / excess | Home lab wide Follow / Back / excess | Excess difference in each environment |
| --- | --- | --- | --- | ---: |
| `business-ecommerce-system` | 2 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 |
| `business-warehouse-external` | 3 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 |
| `technical-warehouse-system` | 2 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 |
| `technical-accounting-external` | 3 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 |

### Human walkthroughs and test review

Use the reader account in each environment and the standard Order Fulfilment fixture for the visual walkthroughs. Record the operator and date with each result. For the visual walkthrough, find the exact label and source in the graph, pan or zoom, and open its details without following an intermediate node.

| Check | Scenario | Mac local | Windows home lab |
| --- | --- | --- | --- |
| B16, technical reader | Start at **Fulfilment processing · fixture/warehouse**. Find **Accounting · fixture/warehouse** three hops away. | Pass, Jamie, 2 December 2026. Found Accounting by eye and opened its details without following an intermediate node. The browser verified the exact entity. | Pass, Jamie, 2 December 2026, using Mac Chromium against the deployed build. Found Accounting by eye and opened its details without following an intermediate node. Jamie also reported that the graph and details scroll area stays fixed in height as the browser window gets taller. [Viewport follow-up #304](https://github.com/jamiemitchellconsultants/division-ontology/issues/304) |
| B16, business reader | Start at **Order processing · fixture/ecommerce**. Find **Warehouse fulfilment · fixture/ecommerce** three hops away. | Pass, Jamie acting as the business reader, 2 December 2026. Found the target by eye and opened its details without following an intermediate node. | Pass, Jamie acting as the business reader, 2 December 2026, using Mac Chromium against the deployed build. Found the target by eye and opened its details without following an intermediate node. |
| Q7, screen reader | Record the screen reader and browser versions. Listen for the expansion, cap, retry and reload announcements and confirm the keyboard route. | Browser and keyboard checks passed. A controlled run exposed all four statuses in a polite live region. Jamie deferred VoiceOver listening on 2 December 2026. | Deployed live-region and keyboard checks passed. Jamie could not start VoiceOver on the Mac client and deferred the listening walkthrough on 2 December 2026. |
| Executable-test review | Review the plain-language executable checks above and record the reviewer’s approval. | Approved by Jamie on 2 December 2026. | Approved by Jamie on 2 December 2026. Deployed Q2 failed on 2 December and passed on the 3 December rerun at `7e3a56a`. |

### Repository tests

- `npm test` passed 388 tests with loopback available.
- The read-only Mac B9 regression passed three times after the comparison fixture was scoped to the opt-in request.
- The PostgreSQL-backed .NET run with a two-minute inactivity limit completed 640 tests before the timeout. Two older wide paging cases were active at that point. The first full run completed 668 of 669 tests. Codex interrupted it while its final impact test was still active, and that test failed during host disposal. The uninterrupted full rerun with disposable PostgreSQL passed all 669 tests with zero skipped, including both wide paging cases. An isolated scheduler run passed all 21 tests after an intermittent ordering assertion in a broader run. [Scheduler test follow-up #303](https://github.com/jamiemitchellconsultants/division-ontology/issues/303)
