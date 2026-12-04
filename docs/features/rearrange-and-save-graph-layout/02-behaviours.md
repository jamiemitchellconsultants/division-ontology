---
feature: 305
slug: rearrange-and-save-graph-layout
phase: analyst
sources: [01-vision.md]
---

# Rearrange and save graph layout — behaviours

[Feature #305](https://github.com/jamiemitchellconsultants/division-ontology/issues/305) · [Analyst Behaviours #307](https://github.com/jamiemitchellconsultants/division-ontology/issues/307)

The scenarios follow the five outcomes in the [vision](01-vision.md) and the product owner's handoff on #305. They extend the [Knowledge Graph Explorer](../knowledge-graph-explorer/02-behaviours.md) as changed by [Incremental graph expansion](../incremental-graph-expansion/02-behaviours.md). Behaviours from those features are named as `knowledge-graph-explorer#B<n>` and `incremental-graph-expansion#B<n>`. Each of them carries on unchanged unless a behaviour here says otherwise.

A **GraphArrangement** (an **arrangement** for short) is a named, saved picture of the graph. It holds:

- its focus entity;
- its direction (**Incoming**, **Outgoing** or **Both**);
- its viewport: the graph point at the centre of the view, and the zoom. Restoring it puts the same point at the centre at the same zoom, whatever the size of the window;
- the position of every entity drawn when it was saved, whether or not the reader dragged it;
- its owner and when it was last saved.

An arrangement is either **personal** or **shared**:

- A **personal** arrangement belongs to the reader who saved it. It appears only in that reader's own list, but any signed-in reader can open it from its link.
- A **shared** arrangement was saved by a workspace manager, meaning a user with `ManageKnowledgeGraph`. It appears in every reader's list. A manager can mark one shared arrangement as the **default arrangement** for its focus entity.

A **held entity** is one whose position the explorer keeps fixed: either the reader moved it, or an arrangement put it there. Automatic placement and expansion never move a held entity. The **held positions** are the positions of the held entities in the open explorer.

## Behaviours

### Outcome 1 — Readers can bring important relationships forward

#### B1 — Drag an entity to where the reader wants it (P1)

**Given** the explorer shows a graph, **when** the reader drags an entity and lets go, **then** the entity stays where it was dropped and becomes held, and its relationships are redrawn to follow it.

- Dragging neither follows the entity nor changes the focus, viewport, selection or loaded graph.
- A press and release that does not move the entity is a click, and selects it as in `incremental-graph-expansion#B14`.
- An entity can be dragged while expansion is running.

#### B2 — Expansion never moves a held entity (P1)

**Given** the reader has moved one or more entities, **when** further hops arrive, **then** no held entity moves. New entities are placed near the entity they connect to, as in `incremental-graph-expansion#B4`, including when that entity is held. Entities the reader has not moved keep the stability of `incremental-graph-expansion#B4`, so only the reader ever moves an entity that is already drawn.

#### B3 — Move several entities together (P2)

**Given** the reader has selected several entities, using shift-click or by dragging a selection box on empty canvas, **when** they drag one of the selected entities, **then** all the selected entities move together, keep their positions relative to one another, and all become held. Panning by dragging empty canvas still works when no selection box is being drawn. The gesture that switches between panning and box selection is for the architect.

#### B4 — Move an entity without dragging (P1)

**Given** an entity is selected, **when** the reader moves it from the keyboard, **then** each arrow key moves it a small step, shift with an arrow key moves it a large step, and the entity becomes held. **Given** an entity is selected, **when** the reader chooses its **Move** action and then clicks or taps a point on the canvas, **then** the entity moves to that point and becomes held. Both routes give the same result as dragging (B1). The **Move** action is the single-pointer alternative to dragging that WCAG 2.2 requires (Q5).

#### B5 — Moved positions survive following and Back (P1)

**Given** the reader has moved entities, **when** they follow another entity (`incremental-graph-expansion#B19`), **then** every held entity stays held where it is. **When** they use **Back** without any reload in between, **then** the previous focus, viewport and selection return as in `incremental-graph-expansion#B19`, with every held position unchanged.

#### B6 — Moved positions survive a restart (P1)

**Given** the reader has moved entities or opened an arrangement, **when** the explorer restarts expansion because the direction changed, the reader chose **Reload**, a contribution was saved (`knowledge-graph-explorer#B13`) or Back reloaded the view (`incremental-graph-expansion#B19`), **then**:

- each held entity that loads again returns to its held position and stays held;
- entities that are not held are placed automatically around the held ones;
- if the focus is unchanged, the viewport stays as it was. Otherwise the view is fitted to the focus as in `incremental-graph-expansion#B19`.

Held positions are kept only while the explorer is open. They are lost when the reader leaves the explorer, unless they have been saved in an arrangement. This replaces the release of the loaded graph's positions in `incremental-graph-expansion#B8`; the loaded graph itself is still released and fetched again.

#### B7 — Reset to automatic placement, and undo it (P2)

**Given** some entities are held, **when** the reader chooses **Reset layout**, **then** no entity is held any more, and the explorer restarts from the current focus and direction with automatic placement, as in `incremental-graph-expansion#B1`. **Given** a reset has just happened, **when** the reader chooses **Undo reset** before they move an entity, save, or leave the explorer, **then** the held positions from before the reset return, as in B6. Resetting does not change any saved arrangement.

### Outcome 2 — Arrangements can be found again

#### B8 — Save a new arrangement (P1)

**Given** the explorer shows a graph, **when** the reader chooses **Save as** and gives a name, **then** a new personal arrangement is saved. It records:

- the current focus, direction and viewport;
- the position of every entity drawn at that moment;
- the reader as owner, and the time it was saved;
- enough to tell later whether its saved entities, or the relationships they have in its direction, have changed (B30).

The arrangement becomes the open arrangement, and every entity it holds is held. Names have 1 to 100 characters, and a reader's own arrangement names are unique ignoring case. **Given** the reader already has an arrangement with that name, **when** they save, **then** they are asked to pick another name or replace the existing one. The explorer says whether the save worked.

#### B9 — Save changes to the open arrangement (P1)

**Given** an arrangement is open and the reader is allowed to change it, **when** they choose **Save**, **then** the arrangement is updated with the current focus, direction, viewport and the position of every drawn entity, keeping its name and link. Owners may change their personal arrangements, and managers may change shared ones (B17). **Given** the reader is not allowed to change the open arrangement, **then** **Save** is not offered, and **Save as** makes a personal copy under a new name (B8).

#### B10 — Rename or delete one's own arrangements (P1)

**Given** a reader owns a personal arrangement, **when** they rename it, **then** the new name follows the rules in B8 and its link keeps working. **When** they delete it and confirm, **then** it leaves their list, its link stops working (B12) and the explorer's current view is unchanged. Deleting cannot be undone.

#### B11 — Choose an arrangement by name (P1)

**Given** a signed-in reader, **when** they open the arrangements list in the explorer, **then** it shows their own personal arrangements and every shared arrangement. Each entry shows its name, its focus entity's label and source, whether it is personal or shared, whether it is a default, and when it was last saved. Typing in the list filters it by name or focus label. **When** the reader chooses an entry, **then** that arrangement opens (B14). Other readers' personal arrangements never appear in the list.

#### B12 — Open an arrangement from its link (P1)

**Given** an arrangement, **when** a reader chooses **Copy link**, **then** they get a link that identifies that arrangement. **Given** a signed-in reader with `ReadKnowledgeGraph` opens the link, **then** the arrangement opens (B14), whether it is personal or shared and whoever owns it.

- A reader who is not signed in is asked to sign in first, as for the explorer today.
- A reader who opens someone else's personal arrangement sees it read-only, and can make their own copy with **Save as** (B9).
- **Given** the arrangement has been deleted, **when** the link is opened, **then** the explorer says the arrangement no longer exists and offers search. No other graph opens in its place.

#### B13 — Open an entity on its best arrangement (P1)

**Given** a reader opens an entity's graph from a search result, an entity page or any other entry route (`incremental-graph-expansion#B1`), **then** the explorer opens:

1. the reader's own most recently saved personal arrangement with that focus, if they have one;
2. otherwise the default arrangement for that entity, if a manager has marked one;
3. otherwise automatic placement, as in `incremental-graph-expansion#B1`.

The view picker (B28) shows which one opened, and lets the reader switch to another in one choice. Following an entity inside the explorer (`incremental-graph-expansion#B19`) does not open an arrangement. Instead, the view picker updates to show the arrangements for the new focus.

#### B28 — See and pick the views for the current focus (P1)

**Given** the explorer is open, normal or maximised, **when** the reader looks at its toolbar, **then** a **view picker** is always visible. It names the open arrangement, or says "Automatic placement", and shows how many arrangements exist for the current focus. **When** the reader opens the picker, **then** it lists, for the current focus only, in this order:

1. the default arrangement, marked as the default;
2. the reader's own arrangements, newest first;
3. the other shared arrangements;
4. **Automatic placement**.

Each entry shows its name, whether it is personal or shared, who last saved it and when. The open view is marked. **When** the reader chooses an entry, **then** that view opens as in B14, after the warning in B15, or automatic placement starts as in `incremental-graph-expansion#B1`. Choosing takes one action from the open picker, and the picker works from the keyboard and with assistive technology (Q5). The full list across every focus stays in the arrangements list (B11), which the picker links to.

#### B29 — Show which shared views are new or changed (P2)

**Given** a shared arrangement for the current focus was created, changed, or newly marked as the default after the reader last opened it, **when** the reader looks at the view picker, **then** the picker shows that a view is new or changed, and the entry is marked until the reader opens it. Personal arrangements are never marked, because only their owner changes them.

#### B14 — Restore an arrangement (P1)

**Given** a reader opens an arrangement by any route (B11, B12, B13), **then**:

- the explorer uses the arrangement's direction and viewport;
- it draws the focus, then draws each saved entity at its saved position as soon as that entity loads;
- every saved entity is held;
- automatic expansion then continues around the view as in `incremental-graph-expansion#B2` and `incremental-graph-expansion#B18`, and places new entities without moving saved ones (B2).

Saved entities are loaded even when they lie outside the expansion area. They count towards the loaded-graph cap (`incremental-graph-expansion#Q10`). If the saved entities alone reach the cap, all of them are still drawn, and expansion stops and says so as in `incremental-graph-expansion#B10`. Opening an arrangement replaces any unsaved held positions in the explorer, after the warning in B15.

#### B15 — Show unsaved changes and warn before losing them (P2)

**Given** an arrangement is open, **when** the reader moves an entity, follows, or changes direction, **then** the explorer shows that the arrangement has unsaved changes. **Given** there are unsaved changes or held positions that no arrangement holds, **when** the reader opens another arrangement, chooses **Reset layout** or leaves the explorer, **then** they are offered **Save**, where allowed, **Save as**, **Discard** or **Cancel**. Leaving the page is covered as far as the browser permits.

### Outcome 3 — Managers can set what others see first

#### B16 — Share an arrangement (P1)

**Given** a user with `ManageKnowledgeGraph`, **when** they choose **Save as shared** with a name, **then** a new shared arrangement is saved as in B8, and it appears in every reader's arrangements list. The manager can start from automatic placement, from their own personal arrangement or from someone else's. Shared arrangement names are unique among shared arrangements, ignoring case. The arrangement records who created it, and later who last changed it.

#### B17 — Managers look after every shared arrangement (P1)

**Given** a user with `ManageKnowledgeGraph`, **when** they open any shared arrangement, including one another manager created, **then** they can **Save** changes to it (B9), rename it, and delete it after confirming. Deleting a default arrangement also removes the default (B18). A reader without `ManageKnowledgeGraph` can open shared arrangements and copy them with **Save as**, but cannot change, rename or delete them. Managers cannot change, rename or delete another reader's personal arrangement.

#### B18 — Mark the default arrangement for an entity (P1)

**Given** a user with `ManageKnowledgeGraph` and a shared arrangement, **when** they mark it as the default, **then** it becomes the default arrangement for its focus entity. An entity has at most one default, so marking another one replaces the old default, which stays shared. **When** a manager unmarks the default, **then** the entity has no default. Personal arrangements cannot be marked. **Given** a manager saves a default arrangement with a different focus, **then** it stops being the default for the old entity, and the manager is told so before saving.

#### B19 — Enforce who may share, change and mark (P1)

**Given** a user without `ManageKnowledgeGraph`, **when** they use the explorer, **then** **Save as shared**, default marking and changes to shared arrangements are not offered. **Given** any request to share, change, rename, delete or mark an arrangement, **when** the requester is not allowed to (their role has been removed since the page opened, or they are not the owner of a personal arrangement), **then** the request is refused with the reason, nothing is changed, and the reader's work in the explorer is kept so they can **Save as** a personal copy.

#### B20 — Do not overwrite someone else's newer save (P2)

**Given** a reader opened an arrangement, **when** they save changes after it was saved again by someone else, or by them in another window, **then** the save is refused, the explorer says the arrangement has changed since it was opened, and the reader can **Save as** a new arrangement, open the newer version, or replace it after confirming.

### Outcome 4 — Arrangements survive graph changes

#### B30 — Reopen an arrangement after its entities have changed (P1)

**Given** an arrangement was saved, and since then saved entities have stopped being available, or relationships that saved entities have in the arrangement's direction have been added or removed, whether published or contributed, **when** a reader opens it, **then**:

- every saved entity that is still available is drawn at its saved position and held;
- entities that are no longer available, whether removed from the published knowledge, removed as contributions, or excluded as unavailable endpoints, are left out, along with their relationships;
- entities that the arrangement does not hold, including newly published neighbours of saved entities, are placed automatically around the saved ones without moving them (B2);
- the explorer says the arrangement's entities have changed since it was saved, and how many saved entities are no longer available.

**Given** nothing since the save has touched the saved entities or their relationships in the arrangement's direction, for example a new snapshot that leaves them alone, an annotation, or changes elsewhere in the graph, **when** a reader opens the arrangement, **then** it is restored as in the first three points above, and no change notice is shown. Changes to an entity's label or description do not count as a change.

The arrangement itself is not changed until someone saves it.

#### B22 — Point out entities that are new to the arrangement (P2)

**Given** an arrangement has been reopened after its entities changed (B30), **when** expansion places entities the arrangement does not hold, **then** those entities are marked as new to this arrangement until the reader dismisses the marks, saves, or follows an entity.

#### B23 — Recognise entities by their published identity (P1)

**Given** an arrangement holds an entity's position, **when** it is reopened, **then** the entity is recognised by the same published identity the explorer uses to tell apart entities with the same label in different sources (`knowledge-graph-explorer#B1`). An entity whose identity has changed counts as removed, and its replacement counts as new. Positions are never matched by label.

#### B24 — An arrangement whose focus is no longer available (P1)

**Given** an arrangement's focus entity is no longer available, **when** a reader opens the arrangement by name or link, **then** the explorer says that its focus entity is no longer available and opens no graph. The arrangement stays in the list marked as unavailable, and whoever may change it can delete it. If the same entity becomes available again, the arrangement works again. A default whose focus is unavailable has no effect.

### Outcome 5 — The graph can fill the window

#### B25 — Maximise the graph (P1)

**Given** the explorer is in the normal page layout, **when** the reader chooses **Maximise**, **then**:

- the graph area fills the browser window, above the rest of the page;
- the explorer's own controls stay available within it, including the expansion status, direction, arrangements, **Save**, the details panel and **Restore**;
- the same point of the graph stays at the centre of the view, at the same zoom;
- the loaded graph, held positions, selection and expansion carry on, and nothing is fetched again.

Because the view area is now larger, the expansion area grows with it and expansion resumes, as in `incremental-graph-expansion#B6`.

#### B26 — Keep filling the window when it is resized (P1)

**Given** the graph is maximised, **when** the browser window is resized, **then** the graph area keeps filling the window, the same graph point stays at the centre at the same zoom, and expansion follows the new view area as in `incremental-graph-expansion#B6` and `incremental-graph-expansion#B18`.

#### B27 — Restore the page layout (P1)

**Given** the graph is maximised, **when** the reader chooses **Restore** or presses Escape, **then** the previous page layout returns with the page scrolled as it was, the same graph point at the centre at the same zoom, and keyboard focus on **Maximise**. Escape restores only when no dialog or menu inside the explorer is open; otherwise it closes that first. Each visit to the explorer starts in the normal layout.

## Quality attributes

| Id | Statement and measure | Serves |
| --- | --- | --- |
| Q1 | **Time to first view of an arrangement.** For each route (entity, name, link), time is measured from the reader's choice to the focus and the saved entities among its direct neighbours being drawn at their saved positions. It is compared with the automatic first view of the same entity on the same fixture in the same run (`incremental-graph-expansion#Q1`), each the median of five runs. It passes when the arrangement's median is no more than 10% slower. The time until every saved entity is drawn is reported without a target. Any later phase may change the 10% without pushback, recording the new value and its reason (U14). | Outcome 2 |
| Q9 | **Position fidelity.** After reopening by each route, and again after expansion stops, every saved entity that is still available is drawn within 1 graph unit of its saved position. The graph point at the centre of the view is within 1 graph unit of the saved centre point, and the zoom is within 1% of the saved zoom. Both hold whatever the window size, normal or maximised. | Outcomes 2, 4 |
| Q3 | **Held entities stay held.** Acceptance records every held entity's position before and after: expansion, a follow, **Back**, a direction change, **Reload**, a contribution save, **Maximise**, a window resize and **Restore**. No held entity moves in any of them. This extends `incremental-graph-expansion#Q6` to held entities. | Outcomes 1, 4, 5 |
| Q4 | **Drag responsiveness.** On the reference large fixture (`incremental-graph-expansion#U16`), with the loaded graph at its cap and expansion running, the longest gap between a pointer movement during a drag and the next drawn frame is no more than 200 ms. Any later phase may change the 200 ms without pushback, recording the new value and its reason (U15). | Outcome 1 |
| Q5 | **Accessibility.** WCAG 2.2 AA, as the explorer meets today, including 2.5.7 Dragging Movements (B4). Every action in this feature can be done from the keyboard. These are announced to assistive technology: the name of the open arrangement or "automatic placement", the result of each save, unsaved changes, the "graph has changed" message and entering or leaving **Maximise**. Focus is never lost when the view is maximised or restored. | All |
| Q6 | **Access and privacy.** Every arrangement action needs a signed-in user with `ReadKnowledgeGraph` or `ManageKnowledgeGraph`. An arrangement stores entity identities and positions only, never copies of entity data, so opening one reveals nothing that the reader's own graph permissions would not. Personal arrangements appear only in their owner's list. Sharing, changing shared arrangements and marking defaults are allowed only for `ManageKnowledgeGraph` and are checked on the server for every request. Every save, rename, delete and default change records the acting user and the time. | Outcome 3 |
| Q7 | **Durability.** A saved arrangement survives sign-out, browser changes, application restarts, deployments and new published snapshots, until someone deletes it. It is held with the rest of the workspace's data. | Outcomes 2, 4 |
| Q8 | **Maximise fit.** On desktop and phone widths, within 500 ms after **Maximise**, **Restore** or the end of a window resize, the graph area is within 1 pixel of its target size, and the graph point at the centre of the view has moved by no more than 1 pixel. | Outcome 5 |

## Uncertainties

| Id | Question | Decision or deferral |
| --- | --- | --- |
| U1 | What does an arrangement hold: only dragged entities, or every entity drawn? Does it keep the viewport? | **User:** every entity drawn at save, plus the viewport and the direction (B8, B14). The viewport was first given as "zoom and pan". The architect pushback of 3 December 2026 made it the centre point and zoom (U32). |
| U2 | How does an arrangement relate to direction? | **User**, with U1: it records the direction it was saved in and reopens in that direction (B14). Changing direction afterwards keeps held positions (B6) and shows unsaved changes (B15). |
| U3 | What opens when an entity has no marked default but the reader has their own arrangement for it? | **User:** the reader's own most recently saved arrangement for that entity (B13). |
| U4 | Which wins when an entity has a default and the reader has their own arrangement? | **User:** the reader's own latest. The default is what a reader sees until they save their own, which is how the analyst reads the vision's "for the first time". The default stays one switch away (B13). |
| U5 | What does a link to someone's personal arrangement do when another reader opens it? | **User:** it opens read-only for any signed-in reader, who can copy it with **Save as**. Personal arrangements are unlisted rather than private (B11, B12). |
| U6 | How do dragged positions interact with #277's Follow, Back and restarts? | **User:** held positions are kept across restarts (direction change, **Reload**, contribution save) for the life of the open explorer (B6). **Analyst's call:** Follow and **Back** keep them too (B5). |
| U7 | Can #277's rule that no drawn node moves while hops arrive coexist with nodes moved on purpose? | **Analyst's call:** yes. That rule constrains automatic placement and expansion, not the reader. Only the reader moves an entity that is already drawn (B2, Q3). |
| U8 | Can a reader copy a shared arrangement to edit their own version? | **Analyst's call:** yes, with **Save as** (B9, B17). |
| U9 | Can managers change or delete arrangements other managers shared? | **Analyst's call:** yes, any shared arrangement. This matches `ManageKnowledgeGraph`'s right to edit any contribution in the [runtime workspace](../runtime-knowledge-workspace/02-behaviours.md). Concurrent saves are protected by B20. Managers cannot touch other readers' personal arrangements (B17). |
| U10 | Is there a reset to automatic placement, and can it be undone? | **Analyst's call:** yes, **Reset layout**, with **Undo reset** until the next move, save or departure (B7, P2). |
| U11 | Can a reader move an entity without dragging? | **Analyst's call:** yes, by keyboard and by a select-then-place **Move** action, because the explorer meets WCAG 2.2 AA, and 2.5.7 requires a single-pointer alternative to dragging (B4, Q5). |
| U12 | Does following an entity inside the explorer open that entity's arrangement? | **Analyst's call:** no. That would rearrange what the reader is looking at. The explorer offers the arrangements instead (B13). |
| U13 | Do saved entities outside the expansion area load, and do they count towards the cap? | **Analyst's call:** they always load and they count (B14). An arrangement can hold at most what was drawn, which is bounded by `incremental-graph-expansion#Q10`. |
| U14 | How is "first view no slower than #277" measured, given that #277 sets no target? | **Analyst's call:** against the automatic first view of the same entity in the same run, medians of five, with a 10% tolerance (Q1). Any later phase may change the tolerance without pushback. |
| U15 | How smooth must dragging be? | **Analyst's call:** no gap longer than 200 ms during a drag on the reference large fixture (Q4), stricter than #277's 500 ms for pan and zoom, because the dragged entity must track the pointer. Any later phase may change it without pushback. |
| U16 | Are names unique, and how long can they be? | **Analyst's call:** 1 to 100 characters. Unique, ignoring case, within a reader's own arrangements, and separately among shared arrangements (B8, B16). |
| U17 | What if two people save the same arrangement at once? | **Analyst's call:** the later save is refused and offered **Save as**, open newer or replace (B20, P2). This follows the stale-edit handling for contributions in `knowledge-graph-explorer#B14`. |
| U18 | How are entities recognised when an arrangement is reopened? | **Analyst's call:** by the explorer's published identity, never by label (B23). The research in the vision warns that rebuilt ids break saved references. Keeping published identities stable is the source owners' concern, as AGENTS.md already requires. |
| U19 | What if the focus entity itself is gone? | **Analyst's call:** say so, open no graph, and keep the arrangement in the list marked as unavailable (B24). |
| U20 | Should **Maximise** be remembered between visits? | **Analyst's call:** no. Each visit starts in the normal layout (B27). |
| U21 | What does **Maximise** do on a phone? | **Analyst's call:** the same as on desktop. Browser fullscreen, which hides the browser's toolbars, stays out of scope as in the vision (Q8). |
| U22 | How long are arrangements kept, and what happens to a departed reader's personal arrangements? | **Deferred:** they are kept until deleted (Q7). A retention policy for departed readers belongs with workspace backup and data retention, which is already parked as #53. |
| U23 | Where are arrangements stored, and how are saved entities fetched without walking the graph? | **Deferred to the architect.** |
| U24 | Are arrangements recorded as contributions, with history? | **Out of scope:** the vision excludes version history. Saves record the acting user and time (Q6), but earlier versions are not kept. |
| U25 | Should following an entity open its arrangement, and does "own latest" mean the one saved or the one opened most recently? | **User:** keep the analyst's call for now: following never opens one, and "latest" means most recently saved (B13). **Deferred to the user phase**, whose acceptance walkthroughs judge whether it suits readers. |
| U26 | Should held positions survive a direction change, and should saving while following move an arrangement's focus? | **User:** keep the analyst's calls for now (B6, B9). **Deferred to the user phase**, to be judged in its acceptance walkthroughs. |
| U27 | How do readers see and choose between the views for an entity? | **User:** there must be an easy way to see and pick them. **Analyst's call:** an always-visible view picker for the current focus that switches in one choice (B28), plus marks on shared views that are new or changed (B29, P2). The arrangements list (B11) stays for browsing across every focus. |
| U28 | On a touch screen, a one-finger drag moves an entity but pans when it starts on empty canvas, so a slightly missed entity pans the graph. Is that handled? | **User:** no. It is a limit of the device, and nothing beyond B1 and B4 is added. |
| U29 | Can a reader gather a cluster quickly, such as an entity's neighbours or every entity on one relationship type, to regroup a relationship's entities as Outcome 1's measure describes? | **Out of scope for this feature:** parked as [#332](https://github.com/jamiemitchellconsultants/division-ontology/issues/332), which may become its own feature. Here a reader gathers entities one by one, or with shift-click and box select (B3). |
| U30 | Should marking entities that are new to a reopened arrangement be needed for the first release? | **User:** no, B22 stays P2. In the first release, the change notice and the count of saved entities no longer available (B30, which replaced B21) are enough. |
| U31 | Which changes since a save should trigger the change notice? | **User**, at architect review and in this amendment (3 December 2026): only changes to the arrangement's own entities. That means a saved entity no longer being available, or a relationship that a saved entity has in the arrangement's direction being added or removed, including a link to a newly published neighbour. A new snapshot, an annotation or a change elsewhere that leaves those alone does not trigger it, because every catalog sync activates a new snapshot. Label and description changes do not count. This meets the vision's Outcome 4 measure as written (B30, which replaces B21). |
| U32 | What does a saved viewport restore when the window is a different size, or maximised? | **Analyst's call**, answering the architect pushback of 3 December 2026: the graph point at the centre of the view and the zoom, so a saved picture is centred the same way on any screen. A raw pan offset would point elsewhere at a different window size. Q9 replaces Q2 to measure it. |
| U33 | When the change notice appears, does the reader need to see which entities and relationships are affected? | **User:** no, the notice and the count of saved entities no longer available are enough (B30). Marking entities that are new to the arrangement stays with B22 (P2). |

## Terms

This feature adds one shared ontology term, **GraphArrangement**, to `core/ontology.ttl`. It is defined at the top of this page.

It also uses these interface terms, which describe the screen rather than the domain:

- **personal arrangement**, **shared arrangement** and **default arrangement**, defined above and in B16 and B18;
- **view picker**: the always-visible control for the current focus's views (B28);
- **held entity** and **held positions**, defined above;
- **open arrangement**: the arrangement the explorer currently shows, if any;
- **Maximise** and **Restore** (B25, B27).

It reuses `ReadKnowledgeGraph`, `ManageKnowledgeGraph`, PublishedKnowledgeSnapshot, and #277's **view area**, **expansion area** and **loaded-graph cap**.

## Retired behaviours

Retired in the amendment answering the architect's pushback of 3 December 2026.

| Id | Was | Reason | Replaced by |
| --- | --- | --- | --- |
| B21 | Reopen an arrangement after the graph has changed, with a change notice whenever entities or relationships were published, contributed or removed since the save | The notice now appears only when the arrangement's own entities or their relationships in its direction have changed (U31). Its meaning narrowed. | B30 |
| Q2 | Position fidelity, with zoom and pan matching the saved viewport within 1% | The viewport is now the centre point and zoom, so that it can be restored at any window size (U32). The measure changed. | Q9 |
