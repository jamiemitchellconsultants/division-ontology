---
feature: 244
slug: bound-workspace-api-working-sets
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Search, trace and read contributions

## Find and trace impact

Open **Impact** and enter a change request description. Select **Search**, then **Load more** when available. Each page carries the snapshot it came from, lead support and evidence, and the gaps for the whole search. The same snapshot and query preserve the order of leads on cold and warm reads. Start a new search when the workspace reports that the snapshot changed or a cursor is invalid. **B1–B3**

Choose supported leads and select **Trace impact**. Follow a path to its evidence, or use the command line with the same snapshot and starting points. When more than 500 paths exist, the truncation message identifies the limit. Reduce the depth or split the starting points for a narrower trace. **B4**

## Preview and save an assessment

Start a draft from the impact search. Cite paths and evidence that appear in its traces. Preview to check the content and Markdown. A workspace manager can save or edit a valid draft. A preview and a refused save or edit leave the revision history unchanged. If the workspace changes during drafting, start a draft on the new active snapshot. **B2, B5**

## Search by meaning

Use semantic search from workspace inventory to find matching published entities and current annotations. The search uses the active snapshot and embedding profile. If the workspace reports pending indexing, repeat the search after indexing catches up. **B9**

## Read annotations and codifying relationships

Open entity detail for annotations or published relationship detail for codifying relationships. Select **Next contribution page** for the collection you want to continue. A page can end before 50 items. The graph keeps its own continuation while you read an attached collection. A collection can start with no inline entries and still let you load its first page. **B10–B11**

Select **Open contribution record** on a contribution available in parts. If a read is interrupted after at least one part, select **Resume record**. If the workspace reports that the record or collection is stale, reopen it from detail or from the graph so it uses the current revision. Collection and record reads require workspace reader access. **B8, B12**
