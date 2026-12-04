---
feature: 305
slug: rearrange-and-save-graph-layout
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Arrange the graph and save your views

Move entities on the graph so that the relationships that matter sit together, save the picture as an **arrangement**, and find it again by its entity, its name or its link. Workspace managers can share arrangements with everyone and choose the one each entity opens on. This guide builds on [Explore the knowledge graph](../incremental-graph-expansion/05-user-guide.md).

An arrangement remembers the focus entity, the direction, the view (the point at the centre and the zoom) and where every drawn entity was. A **personal** arrangement is yours: only you see it in your lists, though anyone signed in can open its link. A **shared** arrangement, saved by a workspace manager, appears in everyone's lists.

## Move entities (B1–B4)

- **Drag** an entity and let go. It stays where you dropped it, and its relationships follow. A click without moving still selects it and opens its details.
- **Move several at once.** Shift-click entities to add them to the selection, or hold Shift and drag a box on empty canvas around them. Then drag any selected entity and the others move with it. A box selects only the entities wholly inside it.
- **Pan** by dragging empty canvas without Shift.
- **Without dragging:** select an entity, then use the arrow keys in the graph to move it a small step, or Shift with an arrow key for a large step. Or choose **Move** in its details and click where it should go. Escape cancels **Move**.

An entity you have moved is **held**: the explorer never moves it again while the graph keeps filling in. New entities are placed around it.

## Keep your layout while you explore (B5, B6)

Held entities stay where you put them when you **Follow** another entity, use **Back**, change **Direction**, choose **Reload** or save a note or relationship. If the focus is unchanged, the view stays where it was. Held positions last while the explorer is open. To keep them after you leave, save an arrangement.

## Start again, or undo that (B7)

**Reset layout** releases every held entity and lays the graph out automatically again. **Undo reset** puts them back until you move an entity, save or leave. Resetting never changes a saved arrangement.

## Save an arrangement (B8, B9, B10)

- **Save as** asks for a name (1 to 100 characters) and saves a new personal arrangement. If you already have one with that name, ignoring case, choose **Pick another name** or **Replace**.
- **Save** updates the open arrangement, keeping its name and link. It is offered only on arrangements you may change: your own, or any shared one if you are a manager. On anyone else's, use **Save as** to keep your own copy.
- **Rename** and **Delete** are offered on arrangements you may change. Deleting asks first, cannot be undone, and stops its link working. The graph on screen stays as it is.

The status line under the buttons says whether each save worked.

## Find an arrangement again (B11–B13, B28, B29)

- **The view picker**, under the toolbar, names the open arrangement or says **Automatic placement**, and how many views the focus entity has. Open it to see, in order: the entity's default, your own arrangements (newest first), the other shared ones, and **Automatic placement**. Choose one to switch. Each entry says whether it is personal or shared and when it was last saved. **· new or changed** marks a shared view that was added, changed or made the default since you last opened it.
- **Arrangements**, in the top navigation, lists your own and every shared arrangement for every entity. Type to filter by name or focus.
- **Copy link** copies the arrangement's address. Anyone signed in with graph access can open it. Someone else's personal arrangement opens read-only for them.
- **Opening an entity** from search or an entity page opens your most recently saved arrangement for it. If you have none, it opens the default a manager chose, and otherwise automatic placement. Following an entity inside the explorer keeps your current layout. The picker then lists the new focus's views.

## When you have unsaved changes (B14, B15)

Opening an arrangement draws every saved entity where it was saved, at the saved view, whatever the size of your window, and then the graph keeps filling in around them. Once you move an entity, follow or change direction, **Unsaved changes** shows. If you then open another view, reset the layout or leave the explorer, you are asked to **Save**, **Save as**, **Discard** or **Cancel**. Closing or reloading the browser tab asks too, as far as the browser allows.

## If someone else saved first (B20)

If an arrangement was saved elsewhere after you opened it, your **Save** is refused with **This arrangement has changed since you opened it.** Choose **Open newer** to see their version, **Save as** to keep yours as a new arrangement, or **Replace** (which asks again) to overwrite theirs.

## When the graph has changed (B22–B24, B30)

When an arrangement opens after its own entities changed, it says **This arrangement's entities have changed since it was saved.** It also says how many saved entities are no longer available. Saved entities still there are drawn where they were. Ones that have gone are left out. New neighbours are placed around them and marked **(new)** until you choose **Dismiss marks**, save or follow. Changes elsewhere in the graph, new notes, and new labels or descriptions do not count. Entities are matched by their published identity, never by label, so two entities with the same name in different sources keep their own places.

If an arrangement's focus entity is no longer available, opening it says **This arrangement's focus is no longer available.** and draws nothing. It stays in the list marked **Focus unavailable**, and whoever may change it can delete it. It works again if the entity comes back.

## Fill the window (B25–B27)

**Maximise** makes the graph fill the browser window, with its controls, the view picker and the details panel still inside. The same point stays at the centre at the same zoom, and nothing you loaded or moved is lost. It keeps filling the window when you resize it. **Restore**, or Escape when no dialog or menu is open, returns the page as it was, scrolled where it was, with focus on **Maximise**. Each visit starts in the normal layout.

## For workspace managers (B16–B19)

- **Save as shared** saves an arrangement everyone can find. Shared names are unique, ignoring case. You can start from automatic placement, your own arrangement or anyone else's.
- On any shared arrangement, including another manager's, you can **Save**, **Rename** and **Delete**. Deleting a default also removes it as the default.
- **Mark as default** makes a shared arrangement the one its entity opens on for readers who have no arrangement of their own for it. Marking another replaces it. **Clear default** leaves the entity with none. If you save a default after following to another entity, you are told first that it will stop being the old entity's default.
- You cannot change another reader's personal arrangement, but you can open its link and **Save as**.

Readers without the manager role are not offered sharing or default marking, and the server refuses such changes even if a page still shows them.
