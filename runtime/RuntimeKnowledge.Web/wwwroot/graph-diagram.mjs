const vendor = new URL('./vendor/cytoscape/3.35.0/cytoscape.esm.min.mjs', import.meta.url);
vendor.search = new URL(import.meta.url).search;
const { default: cytoscape } = await import(vendor.href);

const diagrams = new WeakMap();
const ringSpacing = 180;
const cellSize = 140;
const frameBudget = 60;
const badge = { width: 28, height: 22 };
const nodeSize = { width: 120, height: 50 };

let currentMetrics = null;
if (typeof window !== 'undefined') {
  Object.defineProperty(window, '__graphMetrics', { configurable: true, get: () => currentMetrics?.read() });
}

function takeNavigationMark() {
  const marks = typeof window === 'undefined' ? null : window.__graphNavigation;
  return marks?.take(location.href) ?? performance.now();
}

export function diagramFor(host) {
  return diagrams.get(host) ?? null;
}

// Placement's trigonometry leaves a point on a cell's edge, such as one straight above a node at x = 0, a rounding
// error to either side of it, so the same point computed from two anchors fell in two cells and one node was placed
// on another (#359). A point is read to the nearest millionth of a unit first.
const onGrid = value => Math.round(value * 1e6) / 1e6;
export const cellKey = ({ x, y }) => `${Math.floor(onGrid(x) / cellSize)},${Math.floor(onGrid(y) / cellSize)}`;

// How many placed nodes sit in each cell, so a hold can tell whether it empties a cell without a scan.
export function countCells(positions) {
  const counts = new Map();
  for (const spot of Object.values(positions)) takeCell(counts, cellKey(spot));
  return counts;
}

const takeCell = (counts, key) => counts.set(key, (counts.get(key) ?? 0) + 1);

// Puts a node where the reader chose. The old cell is freed only when no other placed node still sits in it: `counts`
// keeps how many nodes are in each cell, so a hold costs the same however many nodes are placed.
export function holdNode(state, id, x, y) {
  const { positions, occupancy } = state;
  const counts = state.counts ??= countCells(positions);
  const old = positions[id];
  positions[id] = { x, y };
  if (old) {
    const oldKey = cellKey(old);
    const left = (counts.get(oldKey) ?? 1) - 1;
    if (left > 0) counts.set(oldKey, left);
    else {
      counts.delete(oldKey);
      occupancy.delete(oldKey);
    }
  }
  const key = cellKey({ x, y });
  takeCell(counts, key);
  occupancy.add(key);
  return state;
}

// Places new nodes beside a placed neighbour. The first node of an empty layout, or `origin` when given, starts at
// (0, 0) instead, so a focus is not anchored beside nodes the reader put down before it arrived (B6).
export function placeBeside(newNodes, edges, positions, occupancy, parents = {}, limit = Infinity, origin = null) {
  const placed = { ...positions };
  const taken = new Set(occupancy);
  const parentOf = { ...parents };
  const neighbours = new Map();
  const link = (from, to) => {
    if (!neighbours.has(from)) neighbours.set(from, []);
    neighbours.get(from).push(to);
  };
  for (const { source, target } of edges) {
    link(source, target);
    link(target, source);
  }
  const placedNow = [];
  const place = (id, anchor) => {
    const origin = placed[anchor];
    const parent = placed[parentOf[anchor]];
    const outward = parent ? Math.atan2(origin.y - parent.y, origin.x - parent.x) : -Math.PI / 2;
    for (let ring = 1; ring < 400; ring++) {
      const slots = 8 * ring;
      for (let step = 0; step < slots; step++) {
        const offset = Math.ceil(step / 2) * (step % 2 === 1 ? 1 : -1);
        const angle = outward + offset * 2 * Math.PI / slots;
        const spot = { x: origin.x + ringSpacing * ring * Math.cos(angle), y: origin.y + ringSpacing * ring * Math.sin(angle) };
        if (taken.has(cellKey(spot))) continue;
        taken.add(cellKey(spot));
        placed[id] = spot;
        parentOf[id] = anchor;
        placedNow.push(id);
        return;
      }
    }
  };

  const seed = origin ?? (Object.keys(placed).length === 0 ? newNodes[0] : undefined);
  if (seed !== undefined && limit > 0 && newNodes.includes(seed) && !Object.hasOwn(placed, seed) && !taken.has(cellKey({ x: 0, y: 0 }))) {
    placed[seed] = { x: 0, y: 0 };
    taken.add(cellKey({ x: 0, y: 0 }));
    placedNow.push(seed);
  }
  let progress = true;
  while (progress && placedNow.length < limit) {
    progress = false;
    for (const id of newNodes) {
      if (placedNow.length >= limit) break;
      if (Object.hasOwn(placed, id)) continue;
      const anchor = (neighbours.get(id) ?? []).find(other => Object.hasOwn(placed, other) && other !== id);
      if (anchor === undefined) continue;
      place(id, anchor);
      progress = true;
    }
  }
  return { positions: placed, occupancy: taken, parents: parentOf, placed: placedNow };
}

export function expansionArea(extent) {
  return { x1: extent.x1 - extent.w, y1: extent.y1 - extent.h, x2: extent.x1 + 2 * extent.w, y2: extent.y1 + 2 * extent.h };
}

export function insideArea(area, positions, ids) {
  return ids.filter(id => {
    const spot = positions[id];
    return spot && spot.x >= area.x1 && spot.x <= area.x2 && spot.y >= area.y1 && spot.y <= area.y2;
  });
}

export function settle(callback, delayMs = 250) {
  let timer = null;
  const run = (...args) => {
    clearTimeout(timer);
    timer = setTimeout(() => {
      timer = null;
      callback(...args);
    }, delayMs);
  };
  run.cancel = () => {
    clearTimeout(timer);
    timer = null;
  };
  return run;
}

export function badgeHit(node, position) {
  if (!position || !node.hasClass('busy')) return false;
  const centre = node.position();
  const right = centre.x + nodeSize.width / 2;
  const top = centre.y - nodeSize.height / 2;
  return position.x >= right - badge.width && position.x <= right && position.y >= top && position.y <= top + badge.height;
}

export function badgeImage(ink, paper) {
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${badge.width}" height="${badge.height}"><rect width="${badge.width}" height="${badge.height}" rx="4" fill="${ink}"/><text x="50%" y="16" text-anchor="middle" font-family="system-ui" font-size="14" fill="${paper}">+</text></svg>`;
  return `data:image/svg+xml;utf8,${encodeURIComponent(svg)}`;
}

// Cytoscape's hit test lets an edge within 8 screen pixels win over a node, which covers whole
// nodes when zoomed far out. A pointer inside a node's box always means that node (B11).
function tapTarget(event) {
  const { target, position, cy } = event;
  if (target.isNode() || !position) return target;
  const inside = cy.nodes().filter(node => {
    const centre = node.position();
    return Math.abs(position.x - centre.x) <= nodeSize.width / 2 && Math.abs(position.y - centre.y) <= nodeSize.height / 2;
  });
  return inside.empty() ? target : inside[inside.length - 1];
}

// A plain click replaces the selection, shift-click toggles a node in it and shift-drag on empty canvas draws a box; a plain drag on empty
// canvas still pans. Cytoscape moves the whole selection when one selected node is dragged (B3). Selection is
// Cytoscape's own state, separate from the app's `inspected` class.
export const interactionOptions = {
  boxSelectionEnabled: true,
  selectionType: 'single',
  autounselectify: false,
  autoungrabify: false,
  userPanningEnabled: true
};

export function bindGraphActions(cy, callbacks) {
  cy.on('tap', event => {
    if (event.target === cy) cy.$(':selected').unselect();
  });
  cy.on('tap', 'node, edge', event => {
    const target = tapTarget(event);
    if (target.isNode() && badgeHit(target, event.position)) callbacks.loadMore?.(target.id());
    else callbacks.inspect(target.id());
  });
  cy.on('dbltap', 'node, edge', event => {
    const target = tapTarget(event);
    if (target.isNode() && !target.hasClass('focus') && !badgeHit(target, event.position)) callbacks.follow(target.id());
  });
}

export function reconcileEdges(cy, edges) {
  for (const edge of edges) {
    let element = cy.getElementById(edge.id);
    if (element.empty()) {
      element = cy.add({ group: 'edges', data: edge });
    } else {
      if (element.data('source') !== edge.source || element.data('target') !== edge.target) {
        element = element.move({ source: edge.source, target: edge.target });
      }
      element.data(edge);
    }
    element.toggleClass('workspace', edge.origin === 'runtime');
  }
  return cy.collection(edges.map(edge => cy.getElementById(edge.id)));
}

export function createGraphMetrics(clock = () => performance.now(), nextFrame = callback => requestAnimationFrame(callback)) {
  let start = null, firstViewMs = null, stoppedMs = null, firstPage = null, longest = 0, longestDrag = 0;
  let dragPending = null, dragQueued = false;
  let pending = null, queued = false, loadedNodes = null, stopReason = null;
  const copy = positions => Object.fromEntries(Object.entries(positions).map(([id, spot]) => [id, { x: spot.x, y: spot.y }]));
  return {
    open(at = clock()) {
      start = at; firstViewMs = null; stoppedMs = null; firstPage = null; longest = 0; longestDrag = 0;
      dragPending = null;
      pending = null; loadedNodes = null; stopReason = null;
    },
    get opened() { return start !== null; },
    get drawn() { return firstViewMs !== null; },
    firstDraw(positions) {
      if (start === null || firstViewMs !== null) return;
      firstViewMs = clock() - start;
      firstPage = copy(positions);
    },
    input(at = clock()) {
      if (pending === null) pending = at;
      if (queued) return;
      queued = true;
      nextFrame(() => {
        queued = false;
        if (pending === null) return;
        longest = Math.max(longest, clock() - pending);
        pending = null;
      });
    },
    drag(at = clock()) {
      if (dragPending === null) dragPending = at;
      if (dragQueued) return;
      dragQueued = true;
      nextFrame(() => {
        dragQueued = false;
        if (dragPending === null) return;
        longestDrag = Math.max(longestDrag, clock() - dragPending);
        dragPending = null;
      });
    },
    stop(reason, count) {
      if (start === null) return;
      stoppedMs = clock() - start;
      stopReason = reason;
      loadedNodes = count;
    },
    snapshot() {
      return Object.freeze({
        firstViewMs, expansionStoppedMs: stoppedMs, longestInputGapMs: longest, longestDragGapMs: longestDrag, loadedNodes, stopReason,
        firstPagePositions: firstPage ? copy(firstPage) : null
      });
    }
  };
}

export function createRenderer(cy, callbacks, options = {}) {
  const requestFrame = options.requestFrame ?? (callback => requestAnimationFrame(callback));
  const cancelFrame = options.cancelFrame ?? (handle => cancelAnimationFrame(handle));
  const extent = options.extent ?? (() => cy.extent());
  // A render carries only elements that are new or changed since the last one, so the renderer keeps the whole
  // exploration here and a new generation starts it again.
  let generation, model, positions = {}, occupancy = new Set(), counts = new Map(), parents = {};
  let nodesById = new Map(), edgeEnds = [], edgeSlots = new Map(), waitingEdges = new Map();
  let pendingNodes = [], pendingEdges = [], scheduled = null, needsFit = false, disposed = false, lastReport = null;
  let moving = false, fitting = false, pendingFly = null, forceReport = false;
  let held = {}, heldIds = new Set(), armedId = null;
  // Entities new to a reopened arrangement (B22). A model carries the whole list only when it changed.
  let marked = new Set();

  const nodeClasses = (element, node) => {
    const isNew = marked.has(node.id);
    element.toggleClass('new-to-arrangement', isNew);
    // The mark is in the label too, so it never relies on the border alone (Q5).
    element.data('label', isNew ? newLabel(node.label) : node.label);
    element.data('display', fitLabel(node.label, isNew ? ' (new)' : ''));
    element.toggleClass('focus', node.id === model.focus);
    element.toggleClass('busy', Boolean(node.busy));
    element.toggleClass('expanding', node.expansion === 'Expanding');
    element.toggleClass('failed', node.expansion === 'Failed');
    element.toggleClass('inspected', node.id === model.selectedId);
  };

  const schedule = () => {
    if (disposed || scheduled !== null || (pendingNodes.length === 0 && pendingEdges.length === 0)) return;
    scheduled = requestFrame(() => {
      scheduled = null;
      drawBatch();
    });
  };

  const drawBatch = () => {
    if (disposed || !model) return;
    const byId = nodesById;
    const heldNow = pendingNodes.filter(id => heldIds.has(id)).slice(0, frameBudget);
    const free = pendingNodes.filter(id => !heldIds.has(id));
    // Held nodes of a new exploration may be put down before the focus, but the focus still starts at the origin.
    const origin = !Object.hasOwn(positions, model.focus) && free.includes(model.focus) &&
      !Object.keys(positions).some(id => !heldIds.has(id)) ? model.focus : null;
    let result = placeBeside(free, edgeEnds, positions, occupancy, parents, frameBudget - heldNow.length, origin);
    let budget = frameBudget - heldNow.length - result.placed.length;
    ({ positions, occupancy, parents } = result);
    countPlaced(result.placed);
    let drawn = [...heldNow, ...result.placed];
    cy.batch(() => {
      for (const id of heldNow) addNode(byId.get(id));
      for (const id of result.placed) addNode(byId.get(id));
      const remaining = [];
      for (const edge of pendingEdges) {
        if (budget > 0 && !cy.getElementById(edge.source).empty() && !cy.getElementById(edge.target).empty()) {
          reconcileEdges(cy, [edge]).toggleClass('inspected', edge.id === model.selectedId);
          budget--;
          drawn.push(edge.id);
        } else {
          remaining.push(edge);
        }
      }
      pendingEdges = remaining;
      if (drawn.length === 0 && pendingNodes.length > 0 && Object.keys(positions).length > 0) {
        const orphan = pendingNodes.find(id => !heldIds.has(id));
        const anchor = Object.keys(positions)[0];
        result = placeBeside([orphan], [{ source: anchor, target: orphan }], positions, occupancy, parents, 1);
        ({ positions, occupancy, parents } = result);
        countPlaced(result.placed);
        for (const id of result.placed) addNode(byId.get(id));
        drawn = result.placed;
      }
    });
    if (pendingFly && !cy.getElementById(pendingFly.id).empty()) fly(pendingFly.id, pendingFly.duration);
    const placedSet = new Set(drawn);
    pendingNodes = pendingNodes.filter(id => !placedSet.has(id));
    if (needsFit && pendingNodes.length === 0 && pendingEdges.length === 0) {
      fitting = true;
      cy.fit(cy.elements(), 34);
      fitting = false;
      needsFit = false;
    }
    report();
    schedule();
    if (pendingNodes.length === 0 && pendingEdges.length === 0) callbacks.idle?.();
  };

  const countPlaced = ids => {
    for (const id of ids) takeCell(counts, cellKey(positions[id]));
  };

  // A copy: Cytoscape keeps the data object it is given, and the "(new)" label written into it must not reach the model's
  // own node, or clearing the mark would put the marked label back (#357).
  const addNode = node => {
    const element = cy.add({ group: 'nodes', data: { ...node }, position: { ...positions[node.id] } });
    nodeClasses(element, node);
  };

  // Moves a drawn (or about to be drawn) node to a spot the reader chose and keeps the grid in step.
  const putAt = (id, x, y) => {
    const state = { positions, occupancy, counts };
    holdNode(state, id, x, y);
    ({ positions, occupancy, counts } = state);
    const element = cy.getElementById(id);
    if (!element.empty()) element.position({ x, y });
  };

  const hold = (id, x, y) => {
    if (disposed || !nodesById.has(id)) return;
    putAt(id, x, y);
    held[id] = { x, y };
    // A node loaded but not drawn yet is drawn at its held spot, not left waiting for automatic placement.
    if (cy.getElementById(id).empty()) heldIds.add(id);
    if (armedId === id) armedId = null;
    callbacks.moved?.([{ id, x, y }]);
    report();
  };

  // A keyboard move of any node ends a pending Move, so the armed node cannot be placed later without notice.
  const moveBy = (id, dx, dy) => {
    armedId = null;
    const spot = positions[id];
    if (spot) hold(id, spot.x + dx, spot.y + dy);
  };
  const armMove = id => { armedId = nodesById.has(id) ? id : null; };
  const disarm = () => { armedId = null; };
  const tapBackground = position => {
    if (armedId === null || !position) return false;
    const id = armedId;
    armedId = null;
    hold(id, position.x, position.y);
    return true;
  };

  const draggedNodes = () => {
    const moved = [];
    cy.nodes().forEach(node => {
      const { x, y } = node.position();
      const known = positions[node.id()];
      if (known && (known.x !== x || known.y !== y)) moved.push({ id: node.id(), x, y });
    });
    return moved;
  };

  const bindDrag = target => {
    target.on('dragfree', () => {
      if (disposed) return;
      const moved = draggedNodes();
      if (moved.length === 0) return;
      for (const { id, x, y } of moved) {
        putAt(id, x, y);
        held[id] = { x, y };
        if (armedId === id) armedId = null;
      }
      callbacks.moved?.(moved);
      report();
    });
  };
  bindDrag(cy);

  const report = () => {
    if (disposed || !model || moving) return;
    const fullyDrawn = pendingNodes.length === 0 && pendingEdges.length === 0;
    const drawn = [];
    for (const node of nodesById.values()) if (node.expansion === 'Unexpanded' && Object.hasOwn(positions, node.id)) drawn.push(node.id);
    const ids = insideArea(expansionArea(extent()), positions, drawn);
    const key = `${generation}|${model.revision}|${fullyDrawn}|${ids.join(',')}`;
    if (key === lastReport && !forceReport) return;
    lastReport = key;
    forceReport = false;
    callbacks.candidates?.(generation, model.revision, ids, fullyDrawn);
  };

  // A restore wins over the fit a new generation asked for.
  const setViewport = viewport => {
    needsFit = false;
    settled.cancel();
    cy.stop();
    moving = false;
    forceReport = false;
    fitting = true;
    cy.viewport({ pan: viewport.pan, zoom: viewport.zoom });
    fitting = false;
  };

  const fly = (id, duration = 400) => {
    const node = cy.getElementById(id);
    if (node.empty()) {
      pendingFly = { id, duration };
      return;
    }
    pendingFly = null;
    cy.stop();
    // The explorer waits for a report of the view it flew to, so always send one once the view
    // settles, even if the fly moved nothing or exposed nothing new.
    moving = true;
    forceReport = true;
    settled();
    cy.animate({ center: { eles: node }, duration });
  };

  const settled = settle(() => {
    moving = false;
    report();
  }, options.settleMs ?? 250);
  cy.on('viewport resize', () => {
    if (disposed || fitting) return;
    moving = true;
    settled();
  });

  return {
    render(next) {
      if (disposed) return;
      if (next.generation !== generation) {
        generation = next.generation;
        callbacks.explorationStarted?.(generation);
        cy.elements().remove();
        nodesById = new Map();
        edgeEnds = [];
        edgeSlots = new Map();
        waitingEdges = new Map();
        positions = {};
        occupancy = new Set();
        counts = new Map();
        parents = {};
        held = {};
        heldIds = new Set();
        marked = new Set();
        armedId = null;
        pendingNodes = [];
        pendingEdges = [];
        needsFit = true;
        lastReport = null;
        moving = false;
        pendingFly = null;
        forceReport = false;
        settled.cancel();
        if (scheduled !== null) cancelFrame(scheduled);
        scheduled = null;
        // A saved arrangement opens on its own view, which wins over the fit (B14).
        if (next.view) restoreView(cy, next.view, setViewport);
      }
      const previous = model;
      model = { generation: next.generation, revision: next.revision, focus: next.focus, selectedId: next.selectedId };
      const restyle = new Set([previous?.focus, previous?.selectedId, next.focus, next.selectedId].filter(Boolean));
      if (Array.isArray(next.newToArrangement)) {
        const now = new Set(next.newToArrangement);
        for (const id of marked) if (!now.has(id)) restyle.add(id);
        for (const id of now) if (!marked.has(id)) restyle.add(id);
        marked = now;
      }
      cy.batch(() => {
        for (const node of next.nodes) {
          const known = nodesById.has(node.id);
          nodesById.set(node.id, node);
          restyle.delete(node.id);
          const element = cy.getElementById(node.id);
          if (!element.empty()) {
            element.data(node);
            nodeClasses(element, node);
          } else if (!known && !Object.hasOwn(positions, node.id)) {
            pendingNodes.push(node.id);
          }
        }
        // The explorer echoes every spot the renderer reported, so an entry equal to the current one is not news.
        const changed = [];
        for (const [id, spot] of Object.entries(next.held ?? {})) {
          const before = held[id];
          held[id] = { x: spot.x, y: spot.y };
          if (!before || before.x !== spot.x || before.y !== spot.y) changed.push(id);
        }
        // The whole held map of this generation applies to any node the first time it arrives.
        for (const id of pendingNodes) {
          if (heldIds.has(id) || !Object.hasOwn(held, id) || Object.hasOwn(positions, id)) continue;
          putAt(id, held[id].x, held[id].y);
          heldIds.add(id);
        }
        for (const id of changed) {
          if (!nodesById.has(id)) continue;
          // Already there, for example placed just above on arrival: putting it there again changes nothing.
          const at = positions[id];
          if (at && at.x === held[id].x && at.y === held[id].y) continue;
          const element = cy.getElementById(id);
          // The pointer owns a node while it is being dragged; its drop reports the spot that wins.
          if (!element.empty() && element.grabbed()) continue;
          putAt(id, held[id].x, held[id].y);
          if (element.empty()) heldIds.add(id);
        }
        for (const id of restyle) {
          const element = cy.getElementById(id);
          if (element.empty()) continue;
          if (nodesById.has(id)) nodeClasses(element, nodesById.get(id));
          else element.toggleClass('inspected', id === model.selectedId);
        }
        for (const edge of next.edges) {
          const ends = { source: edge.source, target: edge.target };
          if (edgeSlots.has(edge.id)) edgeEnds[edgeSlots.get(edge.id)] = ends;
          else {
            edgeSlots.set(edge.id, edgeEnds.length);
            edgeEnds.push(ends);
          }
          if (!cy.getElementById(edge.id).empty()) {
            reconcileEdges(cy, [edge]);
            continue;
          }
          const index = pendingEdges.findIndex(pending => pending.id === edge.id);
          if (index >= 0) pendingEdges[index] = edge;
          else waitingEdges.set(edge.id, edge);
        }
        for (const [id, edge] of waitingEdges) {
          if (!nodesById.has(edge.source) || !nodesById.has(edge.target)) continue;
          waitingEdges.delete(id);
          pendingEdges.push(edge);
        }
      });
      if (pendingNodes.length === 0 && pendingEdges.length === 0) {
        report();
        callbacks.idle?.();
      }
      schedule();
    },
    flyTo: fly,
    hold,
    moveBy,
    armMove,
    tapBackground,
    disarm,
    bindDrag,
    restoreViewport: setViewport,
    dispose() {
      disposed = true;
      cy.stop();
      settled.cancel();
      if (scheduled !== null) cancelFrame(scheduled);
      scheduled = null;
    },
    get pending() {
      return pendingNodes.length + pendingEdges.length;
    },
    get positions() {
      return positions;
    }
  };
}

// The entity's name, on the label's first line, ends with "(new)"; the source line below it stays as it was.
export function newLabel(label) {
  const lines = String(label ?? '').split('\n');
  lines[0] = `${lines[0]} (new)`;
  return lines.join('\n');
}

// Node boxes are a fixed size (hit tests rely on it), and Cytoscape cannot cap a label's lines, so the drawn text is
// wrapped and cut here: the name gets two lines and the source line one, each ending in an ellipsis when it is cut.
// The suffix, such as " (new)", always survives the cut. The full label stays in the node's data and shows on hover.
const labelWidth = 104;
const labelFont = 'bold 11px system-ui';
let labelContext;

function textWidth(text) {
  if (labelContext === undefined) {
    labelContext = typeof document === 'undefined' ? null : document.createElement('canvas').getContext('2d');
    if (labelContext) labelContext.font = labelFont;
  }
  return labelContext ? labelContext.measureText(text).width : text.length * 6.5;
}

export function fitLabel(label, suffix = '', measure = textWidth) {
  const lines = String(label ?? '').split('\n');
  const source = lines.length > 1 ? lines.pop() : null;
  const name = wrapLines(lines.join(' '), source === null ? 3 : 2, suffix, measure);
  return (source === null ? name : [...name, shortenLine(source, '', measure)]).join('\n');
}

function wrapLines(text, maxLines, suffix, measure) {
  const lines = [];
  let rest = text.trim().replace(/\s+/g, ' ');
  while (lines.length < maxLines - 1 && measure(rest + suffix) > labelWidth) {
    let end = 1;
    while (end < rest.length && measure(rest.slice(0, end + 1)) <= labelWidth) end++;
    const space = rest.lastIndexOf(' ', end);
    if (space > 0) end = space;
    lines.push(rest.slice(0, end).trimEnd());
    rest = rest.slice(end).trimStart();
  }
  lines.push(shortenLine(rest, suffix, measure));
  return lines;
}

function shortenLine(text, suffix, measure) {
  if (measure(text + suffix) <= labelWidth) return text + suffix;
  let end = text.length;
  while (end > 1 && measure(`${text.slice(0, end).trimEnd()}…${suffix}`) > labelWidth) end--;
  return `${text.slice(0, end).trimEnd()}…${suffix}`;
}

// Labels smaller than this many CSS pixels on screen are not drawn (B11). The label stays in each
// element's data, so text reappears as the reader zooms back in. Cytoscape compares the threshold
// with font-size × 2^ceil(log2(zoom × devicePixelRatio)), in device pixels, so it is scaled by the
// pixel ratio to hide labels at the same zoom on standard and high-density screens (0.5 and below
// for whole-number ratios).
export const minReadableFontSize = 8;

export function diagramStyles(ink, paper, pixelRatio = 1) {
  const minZoomedFontSize = minReadableFontSize * pixelRatio;
  return [
    { selector: 'node', style: {
      'background-color': paper, 'border-color': ink, 'border-width': 2, color: ink,
      label: 'data(display)', shape: 'round-rectangle', width: 120, height: 50,
      'text-valign': 'center', 'text-wrap': 'wrap', 'text-max-width': '108px',
      'font-family': 'system-ui', 'font-size': 11, 'min-zoomed-font-size': minZoomedFontSize
    } },
    { selector: 'node.focus', style: {
      'background-color': ink, color: paper, 'font-weight': 'bold'
    } },
    { selector: 'edge', style: {
      width: 2, 'line-color': ink, 'target-arrow-color': ink, 'target-arrow-shape': 'triangle',
      'curve-style': 'straight', 'control-point-step-size': 65, 'arrow-scale': 1.2,
      label: 'data(label)', color: ink, 'font-family': 'system-ui', 'font-size': 10,
      'min-zoomed-font-size': minZoomedFontSize,
      'text-background-color': paper, 'text-background-opacity': 1, 'text-background-padding': '3px'
    } },
    { selector: 'edge[?parallel]', style: { 'curve-style': 'bezier' } },
    { selector: 'node.busy', style: {
      'background-image': badgeImage(ink, paper), 'background-width': badge.width, 'background-height': badge.height,
      'background-position-x': '100%', 'background-position-y': '0%', 'background-clip': 'none', 'background-fit': 'none'
    } },
    { selector: 'node.failed', style: { 'border-style': 'dashed' } },
    // B22: an entity new to a reopened arrangement. Dotted, so it does not rely on colour, and in the ink colour. An
    // outline outside the border, so the border keeps its own cues: a failed entity's dashes, an inspected one's colour.
    { selector: 'node.new-to-arrangement', style: { 'outline-style': 'dotted', 'outline-width': 3, 'outline-color': ink } },
    { selector: 'edge.workspace', style: {
      'line-style': 'dashed'
    } },
    { selector: 'node:selected', style: { 'underlay-color': '#2676de', 'underlay-opacity': 0.25, 'underlay-padding': 6 } },
    { selector: 'node.inspected', style: { 'border-color': '#2676de', 'border-width': 4 } },
    { selector: 'edge.inspected', style: {
      'line-color': '#2676de', 'target-arrow-color': '#2676de', width: 4
    } }
  ];
}

// Blazor's preventDefault applies to every key, so the arrow keys are claimed here, and only while a node is
// inspected (Blazor marks the host). An arrow with Alt, Ctrl or Meta stays with the browser, for Back and the like.
export function claimsArrowKey(event, host) {
  return event.target === host && event.key.startsWith('Arrow') && !event.altKey && !event.ctrlKey && !event.metaKey &&
    host.dataset.graphInspecting === 'true';
}

// The graph point at the middle of the drawing area, and the zoom, in graph coordinates.
export function captureView(cy) {
  const pan = cy.pan(), zoom = cy.zoom();
  return { centreX: (cy.width() / 2 - pan.x) / zoom, centreY: (cy.height() / 2 - pan.y) / zoom, zoom };
}

// Puts the view's graph point at the middle of the current area at its zoom, whatever the area's size. The zoom is
// clamped to Cytoscape's range first, so the pan is computed for the zoom actually applied and the point still centres
// (Cytoscape ignores an out-of-range zoom rather than clamping it).
export function restoreView(cy, view, apply = viewport => cy.viewport(viewport)) {
  const zoom = Math.min(cy.maxZoom(), Math.max(cy.minZoom(), view.zoom));
  apply({
    pan: { x: cy.width() / 2 - view.centreX * zoom, y: cy.height() / 2 - view.centreY * zoom },
    zoom
  });
}

// Keeps the centre when the drawing area resizes: returns the observer's callback. Cytoscape keeps the size it last read
// until cy.resize(), which its own observers also call on a 100 ms debounce, so when the callback runs Cytoscape may
// already have the new size and its pan alone no longer says what was at the centre (#359). The centre is taken from
// the size this last saw instead. An observation can arrive after teardown has destroyed Cytoscape, so the callback
// does nothing once the diagram is disposed or Cytoscape is gone.
export function followResize(cy) {
  let area = { w: cy.width(), h: cy.height() };
  return disposed => {
    if (disposed || cy.destroyed()) return;
    const pan = cy.pan(), zoom = cy.zoom();
    const view = { centreX: (area.w / 2 - pan.x) / zoom, centreY: (area.h / 2 - pan.y) / zoom, zoom };
    cy.resize();
    area = { w: cy.width(), h: cy.height() };
    restoreView(cy, view);
  };
}

export function mount(host, dotNetCallbacks) {
  const styles = getComputedStyle(host);
  const ink = styles.getPropertyValue('--graph-ink').trim();
  const paper = styles.getPropertyValue('--graph-paper').trim();
  const cy = cytoscape({
    container: host,
    layout: { name: 'preset', fit: false },
    ...interactionOptions,
    minZoom: 0.08,
    maxZoom: 3,
    style: diagramStyles(ink, paper, window.devicePixelRatio || 1)
  });
  let disposed = false;
  const metrics = createGraphMetrics();
  let stopRequest = null;
  const publish = () => { if (!disposed) currentMetrics = { owner: metrics, read: () => metrics.snapshot() }; };
  const flushStop = () => {
    if (!stopRequest || renderer.pending > 0 || !metrics.drawn) return;
    metrics.stop(stopRequest.reason, stopRequest.count);
    stopRequest = null;
  };
  const record = event => metrics.input(event.timeStamp);
  const recordDrag = event => { if (event.buttons) metrics.input(event.timeStamp); };
  // Cytoscape caches the canvas's page position until the window scrolls or resizes, so a status line
  // or banner above the diagram changing height would aim clicks at the wrong place. Clear the cache
  // before Cytoscape reads a press or wheel (capture runs first).
  const refreshOrigin = () => cy.renderer()?.invalidateContainerClientCoordsCache?.();
  host.addEventListener('pointerdown', refreshOrigin, { capture: true, passive: true });
  host.addEventListener('wheel', refreshOrigin, { capture: true, passive: true });
  const claimArrows = event => {
    if (claimsArrowKey(event, host)) event.preventDefault();
  };
  host.addEventListener('keydown', claimArrows);
  host.addEventListener('wheel', record, { passive: true });
  host.addEventListener('pointerdown', record, { passive: true });
  host.addEventListener('pointermove', recordDrag, { passive: true });
  cy.on('drag', event => metrics.drag(event.originalEvent?.timeStamp));
  const call = (name, ...args) => disposed ? undefined : dotNetCallbacks.invokeMethodAsync(name, ...args)
    .catch(error => { if (!disposed) throw error; });
  const renderer = createRenderer(cy, {
    explorationStarted: () => {
      metrics.open(takeNavigationMark());
      stopRequest = null;
      publish();
    },
    idle: () => {
      if (!metrics.drawn && Object.keys(renderer.positions).length > 0) metrics.firstDraw(renderer.positions);
      flushStop();
    },
    candidates: (generation, revision, ids, fullyDrawn) => call('ExpansionCandidates', generation, revision, ids, fullyDrawn),
    moved: list => call('NodesMoved', list)
  });
  bindGraphActions(cy, {
    inspect: id => call('InspectGraphItem', id),
    follow: id => call('FollowGraphNode', id),
    loadMore: id => call('LoadMoreForNode', id)
  });
  cy.on('tap', event => {
    if (event.target === cy) renderer.tapBackground(event.position);
  });
  cy.on('mouseover', 'node', event => { host.title = event.target.data('label') ?? ''; });
  cy.on('mouseout', 'node', () => host.removeAttribute('title'));

  const follow = followResize(cy);
  const resizeObserver = typeof ResizeObserver !== 'undefined'
    ? new ResizeObserver(() => follow(disposed))
    : null;
  resizeObserver?.observe(host);

  const diagram = {
    render(model) {
      renderer.render(model);
    },

    inspectState() {
      const extent = cy.extent();
      return {
        zoom: cy.zoom(), pan: cy.pan(), extent, area: expansionArea(extent),
        nodes: cy.nodes().map(node => ({ id: node.id(), label: node.data('label'), expansion: node.data('expansion'), ...node.position() }))
      };
    },

    markStop(reason, count) {
      if (reason === 'None') return;
      stopRequest = { reason, count };
      flushStop();
    },

    modelPositions() {
      return { ...renderer.positions };
    },

    captureViewport() {
      return { pan: cy.pan(), zoom: cy.zoom() };
    },

    restoreViewport(viewport) {
      renderer.restoreViewport(viewport);
    },

    captureView() {
      return captureView(cy);
    },

    restoreView(view) {
      restoreView(cy, view, viewport => renderer.restoreViewport(viewport));
    },

    flyTo(id) {
      renderer.flyTo(id);
    },

    moveBy(id, dx, dy) {
      renderer.moveBy(id, dx, dy);
    },

    armMove(id) {
      renderer.armMove(id);
    },

    disarm() {
      renderer.disarm();
    },

    zoomBy(factor) {
      cy.zoom({
        level: cy.zoom() * factor,
        renderedPosition: { x: cy.width() / 2, y: cy.height() / 2 }
      });
    },

    resetZoom() {
      cy.fit(cy.elements(), 34);
    },

    renderedPosition(id) {
      const element = cy.getElementById(id);
      if (element.empty()) return null;
      return element.isNode() ? element.renderedPosition() : element.renderedMidpoint();
    },

    dispose() {
      disposed = true;
      resizeObserver?.disconnect();
      host.removeEventListener('keydown', claimArrows);
      host.removeEventListener('wheel', record);
      host.removeEventListener('pointerdown', record);
      host.removeEventListener('pointermove', recordDrag);
      host.removeEventListener('pointerdown', refreshOrigin, { capture: true });
      host.removeEventListener('wheel', refreshOrigin, { capture: true });
      if (currentMetrics?.owner === metrics) currentMetrics = null;
      renderer.dispose();
      diagrams.delete(host);
      cy.destroy();
    }
  };
  diagrams.set(host, diagram);
  return diagram;
}
