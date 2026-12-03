---
feature: 305
slug: rearrange-and-save-graph-layout
phase: architect
sources: [01-vision.md, 02-behaviours.md]
---

# Rearrange and save graph layout — architecture

[Feature #305](https://github.com/jamiemitchellconsultants/division-ontology/issues/305) · [Architect Structure #308](https://github.com/jamiemitchellconsultants/division-ontology/issues/308)

This design serves the [behaviours](02-behaviours.md) and [vision](01-vision.md). It extends the [Knowledge Graph Explorer](../knowledge-graph-explorer/03-architecture.md) as changed by [Incremental graph expansion](../incremental-graph-expansion/03-architecture.md), and adds arrangement records to the [runtime knowledge workspace](../runtime-knowledge-workspace/03-architecture.md).

The decisions are ADRs 0049–0052. They extend ADRs 0046 and 0047 rather than replace them, so no earlier ADR is retired.

## Components

| Component | Responsibility | Behaviours and qualities |
| --- | --- | --- |
| **Arrangement journal events and projections** (new, `RuntimeKnowledge.Store`, migration `010_arrangements.sql`) | Appends `arrangementSaved`, `arrangementDeleted`, `arrangementDefaultMarked` and `arrangementDefaultCleared` events to the workspace journal. Each `arrangementSaved` carries the whole arrangement. The same transaction updates the rebuildable projections: `arrangements` (one row per arrangement with its current version, name, scope, owner, focus key, direction, viewport (centre point and zoom), saved snapshot id, relationship fingerprint, creator, last saver and time, and the held positions as JSON) and `arrangement_defaults` (focus key to arrangement). Name uniqueness and the one-default rule are enforced by indexes. Replay applies the events like assessment events. | B8, B9, B10, B16, B17, B18, B20, Q6, Q7 |
| **Reader view marks** (new table outside the rebuildable projections) | Records, per reader, the version of each shared arrangement they last opened. It is written by the open route. It is not journalled, so a rebuild clears it and every shared view shows as new once. | B29 |
| **Arrangement routes** (new `ArrangementRoutes.cs`, workspace API) | List, read, create, save, rename, delete, mark and clear default, and open. Every route needs a workspace role. Personal create, save, rename and delete need the caller to be the owner (issuer-qualified subject). Shared create, save, rename, delete and default changes need `ManageKnowledgeGraph`. Saves carry the expected version and return a conflict with the current record when it has moved on. | B8–B12, B16–B20, B24, Q6 |
| **Arrangement opener** (new, workspace API and store) | Resolves an arrangement's held entities against the active snapshot and current contributions, nearest the focus first, in pages. Each page returns the available entities with their labels and sources, the relationships between them and the entities of earlier pages, and the keys that are no longer available. The first page also carries the arrangement record, and the last page says whether the arrangement's entities or their relationships in its direction have changed since it was saved. For the entity route, the first page also carries the view picker's entries and which view to open. | B13, B14, B23, B24, B28, B30, Q1, Q9 |
| **Explorer page and navigation** (`GraphExplorer.razor`, changed) | Adds the routes `/graph/arrangement/{id}` and an arrangement list. On entry by entity, it starts the open request and the usual one-hop request together, and uses whichever applies (B13). Owns the open arrangement, its unsaved-changes state and the save, rename, delete and default actions. Restarts keep the layout memory (B6). | B5, B6, B12, B13, B14, B15, B19 |
| **Layout memory** (new, web services) | Holds the held positions, keyed by published identity, for the life of the open explorer page. It outlives explorations, so direction changes, **Reload**, contribution saves and Back-with-reload put held entities back where they were. It also holds the positions from before a **Reset layout**, for **Undo reset**. | B2, B5, B6, B7, B14, Q3 |
| **Diagram module** (`graph-diagram.mjs`, changed) | Makes nodes grabbable. Reports drags, keyboard moves and **Move** placements as held positions. Supports shift-click and shift-drag box selection, and moves a selection as a group. Draws restored entities at their saved positions with the preset layout and treats held entities as placed for neighbour-anchored placement, so new entities go around them. Marks entities new to a reopened arrangement. Resizes and recentres when maximised, restored or resized. Records metrics for the new qualities. | B1–B4, B14, B22, B25, B26, B30, Q3, Q4, Q8, Q9 |
| **View picker, arrangement list and dialogs** (new, native HTML) | The always-visible view picker for the current focus, the filterable list across every focus, and the save, rename, delete and conflict dialogs. Announces the open view, save results, unsaved changes and the change notice politely to assistive technology. | B10, B11, B15, B20, B28, B29, B30, Q5 |
| **Maximise frame** (new, page layout and CSS) | Turns the explorer's container into a fixed overlay that fills the browser window, with the explorer's own controls inside it. Handles **Restore**, Escape (after any open dialog or menu) and returning focus to **Maximise**. | B25, B26, B27, Q5, Q8 |
| **Expansion scheduler and exploration store** (from #277, changed) | Expands from restored entities as from any loaded node. Counts restored entities against the loaded-graph cap. | B2, B14 |
| **Acceptance harness** (from #277, extended) | Adds the arrangement first-view comparison, position fidelity, held-entity stability, drag responsiveness and maximise-fit checks. | Q1–Q4, Q8 |

## Structure

```mermaid
flowchart LR
    Entry[Search, entity page, link, list] --> Page[Explorer page and navigation]
    Page <--> Memory[Layout memory]
    Page <--> Store[Exploration store]
    Page --> Picker[View picker, list and dialogs]
    Page --> Frame[Maximise frame]
    Page --> Client[WorkspaceClient]
    Client <-->|POST /api/traverse, one hop| API[Workspace API]
    Client <-->|/api/arrangements and open pages| Routes[Arrangement routes and opener]
    Routes --> API
    Routes <--> DB[(Journal, arrangement projections, reader view marks)]
    Store --> Diagram[Diagram module]
    Memory --> Diagram
    Diagram -->|drag, move, select| Page
    Diagram -.->|window.__graphMetrics| Harness[Acceptance harness]
```

### Opening an entity, a link or a list entry

1. **By entity (B13).** The page sends `POST /api/arrangements/open` with the focus key, and the usual first one-hop traversal in the default direction, at the same time. The open response says which view to open, following B13's order: the reader's own most recently saved arrangement, then the default, then automatic placement. It also carries the picker entries (B28) and, when an arrangement applies, its record and first page. If no arrangement applies, the traversal's result is used as today, so an entity with no arrangements opens no slower than before. If an arrangement applies in another direction, the traversal's result is discarded. [ADR 0050](../../adr/0050-open-an-arrangement-as-a-paged-saved-subgraph.md)
2. **By link or list entry (B11, B12).** The page sends `POST /api/arrangements/{id}/open`, which returns the same shape without the choice.
3. **Restoring (B14).** The page starts a new exploration in the arrangement's direction, zooms to the saved zoom with the saved centre point at the centre of the view, whatever the window size (Q9), and puts every held position into the layout memory. The diagram draws each page's entities at their saved positions as they arrive. Further pages are requested with the response's cursor until every held entity is resolved. Expansion then continues from the loaded graph as in #277. Restored entities count towards the loaded-graph cap.
4. **Changes since saving (B30, B24).** The opener reports a change only when the arrangement's own entities have changed: any held entity is no longer available, or the relationships that held entities have in the arrangement's direction differ from those at save time. That includes a new link to a newly published neighbour. A save stores a relationship fingerprint, a hash of the sorted identities of every relationship that a held entity has in the arrangement's direction, published or contributed, following the default unavailable-endpoint rule. When every held entity is still available, the last page recomputes the fingerprint and compares it with the saved one. When any is unavailable, the change is reported without comparing. A new snapshot, an annotation, or a change elsewhere that leaves those relationships alone is not a change, and neither are label or description changes (U31). Unavailable keys are counted across pages, and the page shows the message when the last page arrives. If the focus itself is unavailable, the first page says so and nothing is drawn.

### Saving

**Save as** and **Save** send the focus, direction, the graph point at the centre of the view and the zoom, and the position of every drawn entity, keyed by published identity, with the expected version on **Save**. The API stamps the active snapshot id, computes the relationship fingerprint over the held entities' relationships in the arrangement's direction, appends the event and updates the projections in one transaction. A version mismatch returns a conflict carrying the current record (B20). A refused role or ownership check returns the existing problem-details refusal, and the page keeps the reader's work so they can **Save as** (B19). Saving a default with a new focus clears its default in the same transaction (B18), and deleting a default does too (B17). [ADR 0049](../../adr/0049-keep-graph-arrangements-in-the-workspace-journal.md)

### Moving and holding

Dragging, keyboard moves (arrow keys move by a small step, shift with an arrow by a large one) and **Move** then click all end in the same call: the diagram moves the node, marks it held, records its position in the layout memory and updates the placement occupancy grid. Placement from ADR 0047 already never moves a placed node. Held entities are placed nodes, so expansion goes around them, and the only change is that the occupancy grid follows a moved node. Box selection uses shift-drag on empty canvas, and plain drag on empty canvas still pans. [ADR 0051](../../adr/0051-keep-held-positions-in-a-layout-memory-for-the-open-explorer.md) · [ADR 0052](../../adr/0052-let-readers-move-placed-nodes-and-place-around-them.md)

### Maximise

**Maximise** is a CSS change of the explorer container to a fixed overlay the size of the window, followed by a Cytoscape resize that keeps the same graph point at the centre at the same zoom. A window resize observer repeats the resize while maximised. The larger view area makes the diagram report new expansion candidates, as zooming out does in #277. Browser fullscreen is not used.

## Deployment and runtime

No new service, infrastructure, secret or browser dependency is needed. The feature ships in the existing images and packaging.

| Environment | Where and how it runs | Who can reach it |
| --- | --- | --- |
| **Mac development** | The existing Docker Compose stack. Migration `010_arrangements.sql` runs with the other migrations. | The developer, signed in through local Keycloak. |
| **Home lab** | The existing release behind the shared Caddy, run by LocalAI. The release's migration job applies `010` before the new version serves traffic. | Signed-in home-lab users with a workspace role. |
| **AWS** | The existing S3 and CloudFront web hosting and the API Lambda behind API Gateway. The migration job applies `010` to the PostgreSQL host before the new API version serves traffic. | Signed-in Entra users with a workspace role. |

| Concern | Mac development | Home lab | AWS |
| --- | --- | --- | --- |
| Sign-in and roles | Local Keycloak | Shared Keycloak | Entra ID |
| Arrangement records | Docker PostgreSQL journal and projections | PostgreSQL on persistent storage | PostgreSQL on the private EC2 host's encrypted volume |
| Web assets | Static Blazor from Compose | Static Blazor behind Caddy | S3 and CloudFront |
| Graph rendering | Pinned local Cytoscape module, unchanged | Same | Same |

### Architect's calls

- **No new browser library.** Cytoscape's grab, preset layout, box selection and resize cover dragging, restoring and maximising. The fcose and layout-utilities add-ons are not needed, because ADR 0047's placement already goes around placed nodes.
- **Arrangement ids are random identifiers.** A personal arrangement is readable by link, so its link must not be guessable from another one.
- **Positions are graph coordinates, stored as JSON on the arrangement row.** An arrangement holds at most about the loaded-graph cap's worth of entities, which is small enough to store and read whole.
- **Reader view marks live outside the journal.** They are a convenience, and losing them on a rebuild only shows shared views as new once.
- **Open pages are sized by count, about 200 entities a page, and checked against the existing response byte budget.** The developer may tune the size.
- **Retention follows the workspace.** Arrangements are kept until deleted, and are covered by whatever #53 decides for the journal.
- **Load.** Opening an arrangement makes one request per page instead of walking the graph hop by hop. Saving is one write per save. Neither changes the API's scaling.

## Traceability

| Id | Components and mechanism |
| --- | --- |
| B1 | Diagram makes nodes grabbable and reports the drop; layout memory holds the position; a press with no movement stays a click. |
| B2 | Placement treats held entities as placed (ADR 0047, ADR 0052); the occupancy grid follows moved nodes. |
| B3 | Diagram's shift-click and shift-drag box selection; a group drag holds every selected node. |
| B4 | Diagram's arrow-key moves and the **Move** action's click-to-place, through the same hold call as a drag. |
| B5 | Layout memory is untouched by follow and by Back within an exploration. |
| B6 | Layout memory outlives explorations; a new exploration places returning entities at their held positions; the page keeps the viewport when the focus is unchanged. |
| B7 | Layout memory snapshots positions before **Reset layout** and restores them on **Undo reset**. |
| B8 | Arrangement routes create a personal arrangement; the store appends `arrangementSaved` with positions, the centre point and zoom, snapshot id and relationship fingerprint; owner name index. |
| B9 | Arrangement routes' save with expected version; owner or manager check; **Save as** for read-only arrangements. |
| B10 | Arrangement routes' rename and delete for owners; dialogs confirm the delete. |
| B11 | Arrangement list over `GET /api/arrangements`, filtered by name or focus label, showing own and shared only. |
| B12 | Explorer route `/graph/arrangement/{id}`; the open route serves any reader with a role; sign-in follows the existing flow; a deleted id returns not found. |
| B13 | The open route picks own latest, then default, then automatic; the page races it with the one-hop request. |
| B14 | Opener pages, nearest first; diagram draws at saved positions; layout memory holds them; the scheduler expands from them. |
| B15 | Explorer page compares the layout memory and view with the open arrangement; dialogs offer save, discard or cancel; `beforeunload` covers leaving. |
| B16 | Arrangement routes' shared create under `ManageKnowledgeGraph`; shared name index; creator and last saver recorded. |
| B17 | Arrangement routes let any manager save, rename or delete shared arrangements; delete clears a default in the same transaction. |
| B18 | `arrangementDefaultMarked` and `arrangementDefaultCleared` events; one default per focus key; a save that changes focus clears the default. |
| B19 | Role and ownership checks on every route; the page hides controls by role and keeps work after a refusal. |
| B20 | Expected-version check; conflict response with the current record; dialog offers **Save as**, open newer or replace. |
| B30 | Opener's unavailable-key count, and the comparison on the last page of the fingerprint over held entities' relationships in the arrangement's direction; the page's notice and count after the last page; no notice when neither changed; the record stays unchanged. |
| B22 | Diagram marks entities placed by expansion that the open arrangement does not hold, until dismissed, saved or followed. |
| B23 | Positions are keyed by `PublishedKey`; the opener resolves by key only. |
| B24 | Opener reports an unavailable focus; the list marks it; whoever may change the arrangement may delete it. |
| B25 | Maximise frame overlays the window; diagram resizes and keeps the centre; the scheduler sees the larger view area. |
| B26 | Resize observer repeats the resize while maximised. |
| B27 | **Restore** and Escape return the layout and scroll, keep the centre and focus **Maximise**; each visit starts normal. |
| B28 | View picker fed by the open route's entries and refreshed on follow from `GET /api/arrangements?focus=`. |
| B29 | Reader view marks compared with each shared arrangement's version and default changes. |
| Q1 | One open request for the arrangement and its first page; races the one-hop request on entity entry; harness compares medians with automatic placement. |
| Q9 | Preset placement from saved coordinates, and the saved centre point and zoom restored at any window size; harness compares positions, centre point and zoom after opening and after expansion stops, normal and maximised. |
| Q3 | Layout memory and placement never move held nodes; harness records held positions across each listed event. |
| Q4 | Diagram's input-to-frame measurement during drags on the reference large fixture. |
| Q5 | Native HTML picker, list and dialogs; polite announcements; keyboard moves and the **Move** action for WCAG 2.5.7; focus handling in the Maximise frame. |
| Q6 | Role and ownership checks on the server; arrangements store keys and positions only; random ids; actor and time on every event. |
| Q7 | Journal events replayed on rebuild (ADR 0049); PostgreSQL storage in every environment. |
| Q8 | Maximise frame and diagram resize; harness measures size and centre after **Maximise**, **Restore** and resize at desktop and phone widths. |

## Decisions

- [ADR 0049 — Keep graph arrangements in the workspace journal](../../adr/0049-keep-graph-arrangements-in-the-workspace-journal.md)
- [ADR 0050 — Open an arrangement as a paged saved subgraph](../../adr/0050-open-an-arrangement-as-a-paged-saved-subgraph.md)
- [ADR 0051 — Keep held positions in a layout memory for the open explorer](../../adr/0051-keep-held-positions-in-a-layout-memory-for-the-open-explorer.md)
- [ADR 0052 — Let readers move placed nodes, and place new ones around them](../../adr/0052-let-readers-move-placed-nodes-and-place-around-them.md)
