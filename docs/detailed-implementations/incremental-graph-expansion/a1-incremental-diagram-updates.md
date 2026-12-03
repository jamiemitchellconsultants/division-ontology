---
feature: 277
slug: incremental-graph-expansion
phase: dev-plan
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# A1. Incremental diagram updates (amendment for #282)

Answer the User → Developer pushback on [#282](https://github.com/jamiemitchellconsultants/division-ontology/issues/282). Q2 failed on the home lab at 702 ms. No behaviour or structure changes: the exploration store, diagram module and harness keep their responsibilities in `03-architecture.md`. Only the data passed from the store to the diagram changes, from the whole graph to what changed.

## Evidence

Measured on 3 December 2026 against the Mac demo with seed 17, cap 1,500, concurrency 4 and 1,440 × 1,000.

| Build | Emulation | Longest gap | Expansion stop |
| --- | --- | ---: | ---: |
| `origin/main` at `53bb1ea` + #304 | none | 244 ms | 24.1 s |
| same | 300 ms latency | 125 ms | 40.9 s |
| same | 4× CPU | 1,305 ms | 115.5 s |
| this amendment | none | 60 ms | 8.8 s |
| this amendment | 4× CPU | 232 ms | 36.9 s |

Before the fix, long frames late in the run were dominated by .NET timer work (about 290 ms per frame at 4× CPU), then Cytoscape updates and layout. Natively, building the full diagram model at 1,500 nodes took 10.6 ms and produced 1.3 MB of JSON, against 1.3 ms for a full hop-distance walk. After the fix, no frame exceeded 100 ms unthrottled, and at 4× CPU the only frames over 300 ms were application start-up.

## Task 15 — Attribute long frames in the acceptance harness

- [ ] In `deploy/workspace/graph-regression/measure-run.mjs`, before the cap sample's navigation, read `GRAPH_MEASURE_CPU_THROTTLE` (default 1) and `GRAPH_MEASURE_LATENCY_MS` (default 0). Apply `Emulation.setCPUThrottlingRate` and `Network.emulateNetworkConditions` through the existing CDP session when set, and clear them after the sample.
- [ ] Add an init script that observes `long-animation-frame` entries of at least 100 ms and keeps their start, duration, render start and scripts (invoker, invoker type, duration and source file). Store them with both settings under `samples.capReached.diagnostics`.
- [ ] Run `bash deploy/workspace/local/graph-measure.sh` with each setting. The pass conditions are unchanged.

## Task 16 — Send the diagram only what changed

- [ ] Add `GraphDiagramUpdateTests`:
  - render `GraphDiagram` on an exploration of A → B, C; mark B expanding and merge B → D; the second `render` call carries exactly nodes B (now `Expanded`) and D, and only the edge B → D;
  - merge A → B, then B → A; the second call carries both edges with `parallel: true`;
  - `ExpansionCandidates` maps reported ids, including an unknown id, back to the keys B and C.
- [ ] Add a renderer test in `test/graph-explorer-renderer.test.mjs`: after a full first render, a render of only B (expanded, now the focus, with C selected) and D keeps A, B and C drawn at their positions, moves the focus marker from A to B, marks C inspected, and still reports A, C and D as candidates. An edge whose endpoint has not arrived waits and is drawn once the endpoint arrives in a later render.
- [ ] Run the tests. Expect the first and renderer tests to fail.
- [ ] In `GraphExploration`, append each entity key and each expanded or marked key to `Changes` whenever its entity or expansion state is set.
- [ ] In `GraphDiagram`, replace `Model` with `Changes`. Reset the sent state when the exploration instance changes. Send arrivals in arrival order once their entity is loaded, then keys from `Changes` that were already sent, each once. Send edges from the last sent index. Track the first edge of each node pair, and when a second edge arrives resend the first with `parallel: true`. Cache `GraphNodeId` per key with a reverse map, and use the reverse map in `Node(id)` and `ExpansionCandidates`.
- [ ] In `createRenderer`, keep `nodesById`, the edge ends for placement, and edges waiting for an endpoint, all reset on a new generation. A render upserts its nodes and edges, restyles only the old and new focus and selection, queues unplaced new nodes, and moves waiting edges to the pending queue once both endpoints are known. Selection on an edge is marked when the edge is drawn.
- [ ] Run `npm test` and `dotnet test runtime/RuntimeKnowledge.Tests --filter "FullyQualifiedName~Graph"`. Expect a pass. Rerun the large-fixture measurement unthrottled and with `GRAPH_MEASURE_CPU_THROTTLE=4`, and check Q2.
