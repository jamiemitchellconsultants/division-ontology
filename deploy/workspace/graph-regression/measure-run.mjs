import assert from 'node:assert/strict';
import { checkDragGap, checkFidelity, median, checkFirstView, checkFit, checkHeld, checkMaximisedLayout, checkResponseTime, checkStability, checkStop, coverage, dragBoundMs, firstViewSamples, fitBoundMs, responseBoundMs } from './measure.mjs';
import { arrangementUrl, graphAuthorization, removeArrangement, seedArrangement } from './fixture.mjs';

const start = { sourceId: 'fixture/synthetic-landscape', kind: 'node', identifier: 'https://example.test/landscape/graph#Start' };
const encode = key => Buffer.from(JSON.stringify(key)).toString('base64url');
const nodeId = key => 'n:' + encode({ sourceId: key.sourceId, kind: key.kind, identifier: key.identifier });
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));

async function until(description, condition, timeoutMs = 180000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const value = await condition();
    if (value) return value;
    await pause(100);
  }
  throw new assert.AssertionError({ message: 'Timed out: ' + description });
}

const withDiagram = (page, action, ...args) => page.evaluate(async ({ action, args }) => {
  const host = document.querySelector('[data-graph-diagram]');
  if (!host) return null;
  const bridge = await import(new URL(host.dataset.graphModule, document.baseURI));
  return bridge.diagramFor(host)?.[action](...args) ?? null;
}, { action, args });
const metrics = page => page.evaluate(() => window.__graphMetrics ?? null);

// Drags the given nodes in turn, each drawn at least 40 px inside the diagram, by 60 x 40 px, until `count` nodes have
// moved, and returns the ids of the nodes that moved. A press can grab another node drawn over the one aimed at, most
// often when zoomed out at the cap, so what moved is read from the positions, not assumed (#359). Each drag is logged.
// The diagram's box is read again for every call, as the controls above it can change height.
async function dragNodes(page, ids, count, log = []) {
  const box = await page.locator('[data-graph-diagram]').boundingBox();
  const dragged = [];
  for (const id of ids) {
    const spot = await withDiagram(page, 'renderedPosition', id);
    if (!spot || spot.x < 40 || spot.y < 40 || spot.x > box.width - 40 || spot.y > box.height - 40) continue;
    const before = await withDiagram(page, 'modelPositions'), viewBefore = await withDiagram(page, 'captureViewport');
    await page.mouse.move(box.x + spot.x, box.y + spot.y);
    await page.mouse.down();
    await page.mouse.move(box.x + spot.x + 60, box.y + spot.y + 40, { steps: 8 });
    await page.mouse.up();
    const after = await withDiagram(page, 'modelPositions'), viewAfter = await withDiagram(page, 'captureViewport');
    const moved = Object.keys(after).filter(key => before[key] && (before[key].x !== after[key].x || before[key].y !== after[key].y));
    log.push({ id, spot, viewBefore, viewAfter, moved: moved.map(key => ({ id: key, from: before[key], to: after[key] })) });
    for (const key of moved) if (!dragged.includes(key)) dragged.push(key);
    if (dragged.length >= count) break;
  }
  return dragged;
}
const drawnIds = async page => ((await withDiagram(page, 'inspectState'))?.nodes ?? []).map(node => node.id);

function listen(page) {
  const pending = new Map();
  const log = [];
  page.on('request', request => {
    if (request.method() !== 'POST' || new URL(request.url()).pathname !== '/api/traverse') return;
    const body = request.postDataJSON();
    pending.set(request, { start: nodeId(body.start), cursor: body.cursor ?? null });
    log.push({ start: nodeId(body.start), cursor: body.cursor ?? null, response: null });
    pending.get(request).entry = log[log.length - 1];
  });
  const finish = async request => {
    const item = pending.get(request);
    if (!item) return;
    pending.delete(request);
    try {
      const reply = await request.response();
      const body = await reply.json();
      item.entry.response = new Set(body.entities.map(entity => nodeId(entity.key)));
    } catch { item.entry.response = new Set(); }
  };
  page.on('requestfinished', finish);
  page.on('requestfailed', finish);
  return { pending, log };
}

const longFrameMs = 100;

// Opt-in diagnostics for Q2: emulate a slower CPU or a slower network, and attribute long animation frames to scripts.
async function diagnose(page, cdp) {
  const cpuThrottle = Number(process.env.GRAPH_MEASURE_CPU_THROTTLE ?? 1);
  const latencyMs = Number(process.env.GRAPH_MEASURE_LATENCY_MS ?? 0);
  if (cpuThrottle > 1) await cdp.send('Emulation.setCPUThrottlingRate', { rate: cpuThrottle });
  if (latencyMs > 0) {
    await cdp.send('Network.enable');
    await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: latencyMs, downloadThroughput: -1, uploadThroughput: -1 });
  }
  await page.addInitScript(threshold => {
    window.__graphLongFrames = [];
    if (!PerformanceObserver.supportedEntryTypes?.includes('long-animation-frame')) return;
    new PerformanceObserver(list => {
      for (const frame of list.getEntries()) {
        if (frame.duration < threshold) continue;
        window.__graphLongFrames.push({ startTime: frame.startTime, duration: frame.duration, blockingDuration: frame.blockingDuration,
          renderStart: frame.renderStart, styleAndLayoutStart: frame.styleAndLayoutStart,
          scripts: frame.scripts.map(script => ({ invoker: script.invoker, invokerType: script.invokerType, duration: script.duration,
            source: (script.sourceURL ?? '').split('/').pop() + ':' + (script.sourceFunctionName ?? '') })) });
      }
    }).observe({ type: 'long-animation-frame', buffered: true });
  }, longFrameMs);
  return {
    async collect() {
      const frames = await page.evaluate(() => window.__graphLongFrames ?? null);
      if (cpuThrottle > 1) await cdp.send('Emulation.setCPUThrottlingRate', { rate: 1 });
      if (latencyMs > 0) await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
      return { cpuThrottle, latencyMs, longFrameThresholdMs: longFrameMs, longFrames: frames };
    }
  };
}

export async function measure({ page, origin, snapshot, revision, seed, stage, pass, result, evidence, errors }) {
  const url = origin + '/graph/' + encode(start) + '?direction=outgoing';
  stage('read expansion configuration through the browser origin');
  const config = await page.evaluate(async () => {
    const response = await fetch('/appsettings.json');
    if (!response.ok) throw new Error('The workspace settings could not be loaded');
    return response.json();
  });
  stage('start Chromium heap measurements');
  const cap = config.GraphExpansion?.LoadedNodeCap ?? 1500;
  const concurrency = config.GraphExpansion?.Concurrency ?? 4;
  const cdp = await page.context().newCDPSession(page);
  const report = { snapshot, revision: revision ?? null, fixtureSeed: seed ?? null, cap, concurrency,
    units: { time: 'milliseconds', heap: 'bytes' }, samples: {} };

  stage('measure the Covered stop at a narrow initial extent');
  await page.setViewportSize({ width: 900, height: 700 });
  listen(page);
  await page.goto(url);
  await page.locator('[data-graph-diagram]').waitFor();
  await until('a stop mark', async () => (await metrics(page))?.stopReason);
  const covered = await metrics(page);
  const state = await withDiagram(page, 'inspectState');
  const positions = await withDiagram(page, 'modelPositions');
  const grid = coverage({ area: state.area, nodes: state.nodes });
  const coveredStop = checkStop(covered.stopReason, grid);
  const stability = checkStability(covered.firstPagePositions ?? {}, positions);
  const reachedCovered = covered.stopReason === 'Covered';
  report.samples.covered = { stopReason: covered.stopReason, firstViewMs: covered.firstViewMs,
    expansionStoppedMs: covered.expansionStoppedMs, loadedNodes: covered.loadedNodes,
    occupiedCells: grid.occupied, occupancy: grid.occupancy, uncovered: grid.uncovered.length,
    firstPageNodes: Object.keys(covered.firstPagePositions ?? {}).length,
    firstPageStable: stability.ok, viewport: { width: 900, height: 700 } };
  const problems = [...(reachedCovered ? [] : ['The narrow sample stopped with ' + covered.stopReason + ', not Covered']),
    ...coveredStop.reasons, ...stability.reasons];
  if (problems.length) {
    result('FAIL', 'measure Covered', 'a Covered stop with nothing unexpanded in the 3x3 area and stable first-page positions', problems.join('; '));
    errors.push(new Error(problems[0]));
  } else {
    pass('measure Covered', 'zero unexpanded nodes inside the 3x3 area and stable first-page positions',
      grid.occupied + ' of 9 cells occupied, ' + covered.loadedNodes + ' nodes, stopped after ' + Math.round(covered.expansionStoppedMs) + ' ms');
  }

  stage('measure the cap by zooming out and panning during expansion');
  await page.setViewportSize({ width: 1440, height: 1000 });
  const diagnostics = await diagnose(page, cdp);
  const watcher = listen(page);
  await page.goto(url);
  await page.locator('[data-graph-diagram]').waitFor();
  await until('the first draw', async () => (await metrics(page))?.firstViewMs !== null && (await metrics(page)));
  const box = await page.locator('[data-graph-diagram]').boundingBox();
  const centre = { x: box.x + box.width / 2, y: box.y + box.height / 2 };
  const gaps = [];
  let duringExpansion = 0, atCap = null, gestures = 0;
  const countNodes = async () => (await withDiagram(page, 'inspectState'))?.nodes.length ?? 0;
  const watchCap = async () => {
    if (atCap || await countNodes() < cap) return;
    atCap = { nodes: await countNodes(), inFlight: [...watcher.pending.values()].map(item => item.entry) };
  };
  const stopped = async () => (await metrics(page))?.stopReason === 'CapReached';
  for (; gestures < 200 && !(await stopped()); gestures++) {
    if (watcher.pending.size > 0) duringExpansion++;
    await page.mouse.move(centre.x, centre.y);
    const zoom = (await withDiagram(page, 'captureViewport'))?.zoom ?? 1;
    if (gestures % 2 === 0 && zoom > 0.1) {
      for (let notch = 0; notch < 4; notch++) await page.mouse.wheel(0, 1000);
    } else {
      const dx = (gestures % 2 ? 1 : -1) * 160;
      await page.mouse.down();
      await page.mouse.move(centre.x + dx, centre.y + 40, { steps: 6 });
      await page.mouse.up();
    }
    gaps.push((await metrics(page))?.longestInputGapMs ?? 0);
    await watchCap();
    await pause(150);
  }
  const capped = await until('a CapReached stop', async () => { await watchCap(); return await stopped() && await metrics(page); }, 90000)
    .catch(async error => {
      const view = await withDiagram(page, 'inspectState');
      report.samples.capReached = { failed: true, gestures, nodes: view?.nodes.length ?? null, zoom: view?.zoom ?? null,
        states: Object.fromEntries((view?.nodes ?? []).reduce((counts, node) => counts.set(node.expansion, (counts.get(node.expansion) ?? 0) + 1), new Map())),
        stopReason: (await metrics(page))?.stopReason ?? null, requests: watcher.log.length, inFlight: watcher.pending.size,
        status: await page.locator('[data-graph-expansion]').innerText().catch(() => null) };
      await evidence('expansion-report.json', report);
      throw error;
    });
  await until('in-flight pages to drain', () => watcher.pending.size === 0, 60000);
  const final = await withDiagram(page, 'inspectState');
  const finalIds = new Set(final.nodes.map(node => node.id));
  const crossing = atCap ?? { nodes: final.nodes.length, inFlight: [] };
  const drained = crossing.inFlight.flatMap(entry => [...(entry.response ?? [])]);
  const omitted = [...new Set(drained)].filter(id => !finalIds.has(id));
  const before = watcher.log.length;
  for (let n = 0; n < 3; n++) {
    await page.mouse.wheel(0, n % 2 ? 200 : -200);
    await pause(900);
  }
  const lateRequests = watcher.log.length - before;
  const heap = await cdp.send('Runtime.getHeapUsage');
  const timing = checkResponseTime(gaps);
  const gestureCount = gestures;
  report.samples.capReached = { stopReason: capped.stopReason, firstViewMs: capped.firstViewMs,
    expansionStoppedMs: capped.expansionStoppedMs, finalNodes: final.nodes.length, nodesWhenCapCrossed: crossing.nodes,
    inFlightWhenCapCrossed: crossing.inFlight.length, heapUsedBytes: heap.usedSize, gestures: gestureCount,
    gesturesDuringExpansion: duringExpansion, longestInputGapMs: timing.maximum,
    gapsMs: gaps, requestsAfterCap: lateRequests, responseBoundMs, diagnostics: await diagnostics.collect() };
  const capProblems = [...(capped.stopReason === 'CapReached' ? [] : ['Did not stop at the cap']),
    ...(gestureCount >= 10 ? [] : ['Fewer than ten gestures']),
    ...(duringExpansion > 0 ? [] : ['No gesture happened during expansion']),
    ...(final.nodes.length >= cap ? [] : ['The loaded graph is smaller than the cap']),
    ...(omitted.length === 0 ? [] : [omitted.length + ' entities from in-flight pages were not drawn']),
    ...(lateRequests === 0 ? [] : [lateRequests + ' requests started after the cap']), ...timing.reasons];
  if (capProblems.length) {
    result('FAIL', 'measure CapReached', 'cap reached with in-flight pages drawn, no later requests and gaps within ' + responseBoundMs + ' ms', capProblems.join('; '));
    errors.push(new Error(capProblems[0]));
  } else {
    pass('measure CapReached', 'cap reached with in-flight pages drawn, no later requests and gaps within ' + responseBoundMs + ' ms',
      final.nodes.length + ' nodes, ' + gestureCount + ' gestures (' + duringExpansion + ' during expansion), longest gap ' +
      Math.round(timing.maximum) + ' ms, heap ' + Math.round(heap.usedSize / 1048576) + ' MiB');
  }

  stage('measure held positions and drag responsiveness while expansion runs');
  const heldWatcher = listen(page);
  await page.goto(url);
  await page.locator('[data-graph-diagram]').waitFor();
  await until('the first draw', async () => (await metrics(page))?.firstViewMs !== null && (await metrics(page)));
  const dragBox = await page.locator('[data-graph-diagram]').boundingBox();
  const heldIds = [];
  const dragLog = [];
  const dragThree = async fresh => dragNodes(page, fresh ? await drawnIds(page) : heldIds, 3, dragLog);
  const expanding = async () => !(await metrics(page))?.stopReason || heldWatcher.pending.size > 0;
  const expandingAtFirstDrag = await expanding();
  heldIds.push(...await dragThree(true));
  const earlyGap = (await metrics(page))?.longestDragGapMs ?? 0;
  // Zoom out while expansion runs so the loaded graph reaches the cap, then drag the same nodes again at the cap.
  await page.mouse.move(dragBox.x + dragBox.width / 2, dragBox.y + dragBox.height / 2);
  for (let gesture = 0; gesture < 60 && (await metrics(page))?.stopReason !== 'CapReached'; gesture++) {
    if ((await withDiagram(page, 'captureViewport'))?.zoom > 0.1) for (let notch = 0; notch < 4; notch++) await page.mouse.wheel(0, 1000);
    await pause(200);
  }
  await until('a stop mark after dragging', async () => (await metrics(page))?.stopReason);
  const quiet = async () => {
    let last = -1, since = Date.now();
    await until('expansion and requests to go quiet', async () => {
      const count = (await metrics(page))?.loadedNodes ?? 0;
      if (count !== last || heldWatcher.pending.size > 0) { last = count; since = Date.now(); return false; }
      return Date.now() - since >= 800;
    });
  };
  await quiet();
  const reachedCap = (await metrics(page))?.stopReason === 'CapReached';
  const loadedAtCap = (await metrics(page))?.loadedNodes ?? 0;
  const lateDrag = await dragThree(false);
  // A node a drag at the cap moved instead of the one aimed at is held from now on too.
  for (const id of lateDrag) if (!heldIds.includes(id)) heldIds.push(id);
  const dragPick = positions => Object.fromEntries(heldIds.filter(id => positions[id]).map(id => [id, positions[id]]));
  const lateGap = (await metrics(page))?.longestDragGapMs ?? 0;
  const pick = dragPick;
  const held = pick(await withDiagram(page, 'modelPositions'));
  const dragGap = checkDragGap(Math.max(earlyGap, lateGap));
  const heldChecks = [];
  const settle = quiet;
  // #359: each held node's drawn position through a step, recorded whenever it changes, so a miss shows whether the
  // node arrived away from its held spot or arrived on it and moved later.
  const traceHeld = () => {
    const started = Date.now(), changes = [], last = {};
    let running = true;
    const polling = (async () => {
      while (running) {
        const positions = (await withDiagram(page, 'modelPositions')) ?? {};
        for (const id of heldIds) {
          const at = positions[id] ?? null;
          const key = at ? at.x + ',' + at.y : 'absent';
          if (last[id] !== key) {
            last[id] = key;
            changes.push({ ms: Date.now() - started, id, at });
          }
        }
        await pause(50);
      }
    })();
    return async () => {
      running = false;
      await polling;
      return changes;
    };
  };
  const step = async (name, act, { requirePresent = false } = {}) => {
    const stopTrace = traceHeld();
    const started = Date.now();
    await act();
    await settle();
    const settledMs = Date.now() - started;
    const trace = await stopTrace();
    const after = pick(await withDiagram(page, 'modelPositions'));
    const check = checkHeld(held, after);
    const present = Object.keys(held).length - check.missing.length;
    // At least one held node has to load again here, or the step proves nothing about held positions.
    const ok = check.ok && (!requirePresent || present > 0);
    heldChecks.push({ step: name, ok, moved: check.moved, missing: check.missing, present, settledMs,
      positions: Object.fromEntries(Object.entries(held).map(([id, spot]) => [id, { held: spot, now: after[id] ?? null }])), trace,
      reasons: [...check.reasons, ...(ok || !check.ok ? [] : ['no held node loaded again'])] });
    return check;
  };
  const direction = page.getByLabel('Direction', { exact: true });
  const follow = () => page.locator('[data-graph-follow]').first().click();
  const back = () => page.getByRole('button', { name: 'Back', exact: true }).click();
  await step('follow', follow);
  await step('back', back);
  await step('direction changed', () => direction.selectOption('incoming'));
  await step('direction restored', () => direction.selectOption('outgoing'), { requirePresent: true });
  // B6 ends held positions when the reader leaves the page, so there is no browser reload here. The restart that
  // Back causes after a direction change ("Back reloaded the view") starts a new exploration instead.
  await step('follow before the restart', follow);
  await step('direction changed after following', () => direction.selectOption('incoming'));
  await step('back reloaded the view', async () => {
    await back();
    await page.getByText('The view was reloaded.', { exact: true }).waitFor();
  });
  report.samples.held = { dragged: heldIds, redragged: lateDrag, drags: dragLog, expandingAtFirstDrag, reachedCap, loadedAtCap, cap, longestDragGapMs: dragGap.maximum, dragBoundMs, steps: heldChecks };
  const heldProblems = [...(heldIds.length >= 3 ? [] : ['Only ' + heldIds.length + ' nodes could be dragged']),
    ...(expandingAtFirstDrag ? [] : ['Expansion had already stopped before the first drag']),
    ...(reachedCap && lateDrag.length >= 3 ? [] : ['The loaded graph did not reach the cap (' + loadedAtCap + ' of ' + cap + ' nodes) or three nodes could not be dragged at the cap']),
    ...dragGap.reasons, ...heldChecks.filter(item => !item.ok).map(item => 'After ' + item.step + ': ' + item.reasons.join(', ') +
      (item.moved.length ? ' (moved: ' + item.moved.join(', ') + ')' : ''))];
  if (heldProblems.length) {
    result('FAIL', 'measure held positions', 'every dragged node held within 1 unit and drag gaps within ' + dragBoundMs + ' ms', heldProblems.join('; '));
    errors.push(new Error(heldProblems[0]));
  } else {
    pass('measure held positions', 'every dragged node held within 1 unit and drag gaps within ' + dragBoundMs + ' ms',
      heldChecks.length + ' steps held (' + heldChecks.map(item => item.step + ' ' + item.present + '/' + heldIds.length + ' present').join('; ') +
      '), longest drag gap ' + Math.round(dragGap.maximum) + ' ms');
  }
  stage('measure the maximised frame fills the window at desktop and phone widths, and the restored page');
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto(url);
  await page.locator('[data-graph-diagram]').waitFor();
  await until('the first draw', async () => (await metrics(page))?.firstViewMs !== null && (await metrics(page)));
  // The diagram's border box, the same box the maximised layout is measured by.
  const diagramSize = () => page.evaluate(() => {
    const box = document.querySelector('[data-graph-diagram]').getBoundingClientRect();
    return { w: box.width, h: box.height };
  });
  // The centre of the view in graph units at the current zoom, so a shift can be reported in pixels.
  // #359: with the pan, zoom and the drawing area Cytoscape reports, so a shift shows whether the pan followed the resize.
  const viewOf = async () => {
    const state = await withDiagram(page, 'inspectState');
    const { extent, zoom, pan } = state;
    return { centre: { x: (extent.x1 + extent.x2) / 2 * zoom, y: (extent.y1 + extent.y2) / 2 * zoom }, pan, zoom,
      area: { w: extent.w * zoom, h: extent.h * zoom } };
  };
  // B25/B26: the frame covers the window and the diagram runs from the controls above it to the window's bottom less
  // the frame's padding. The targets are read from the laid-out page, never from the stylesheet's numbers.
  const maximisedGeometry = () => page.evaluate(() => {
    const frame = document.querySelector('.graph-explorer');
    const host = document.querySelector('[data-graph-diagram]');
    const px = value => parseFloat(value) || 0;
    const frameStyle = getComputedStyle(frame), hostStyle = getComputedStyle(host);
    const siblings = [...host.parentElement.children];
    const above = siblings.slice(0, siblings.indexOf(host)).filter(element => {
      const style = getComputedStyle(element);
      return style.display !== 'none' && style.position !== 'absolute' && style.position !== 'fixed';
    });
    const parent = host.parentElement.getBoundingClientRect();
    const controlsBottom = above.length
      ? Math.max(...above.map(element => element.getBoundingClientRect().bottom + px(getComputedStyle(element).marginBottom)))
      : parent.top + px(getComputedStyle(host.parentElement).paddingTop);
    const frameBox = frame.getBoundingClientRect(), hostBox = host.getBoundingClientRect();
    const left = frameBox.left + frame.clientLeft + px(frameStyle.paddingLeft) + px(hostStyle.marginLeft);
    const right = frameBox.left + frame.clientLeft + frame.clientWidth - px(frameStyle.paddingRight) - px(hostStyle.marginRight);
    const top = controlsBottom + px(hostStyle.marginTop), bottom = window.innerHeight - px(frameStyle.paddingBottom);
    return {
      target: { w: right - left, h: bottom - top },
      layout: { viewport: { width: document.documentElement.clientWidth, height: window.innerHeight },
        frame: { top: frameBox.top, left: frameBox.left, right: frameBox.right, bottom: frameBox.bottom },
        framePaddingBottom: px(frameStyle.paddingBottom), controlsBottom, diagramMarginTop: px(hostStyle.marginTop),
        diagram: { top: hostBox.top, bottom: hostBox.bottom } }
    };
  });
  const maximisedTarget = async () => (await maximisedGeometry()).target;
  // Q3: a node dragged before Maximise stays held through Maximise, each resize and Restore.
  const dragged = await dragNodes(page, await drawnIds(page), 1);
  const heldNow = async () => {
    const positions = await withDiagram(page, 'modelPositions');
    return Object.fromEntries(dragged.filter(id => positions[id]).map(id => [id, positions[id]]));
  };
  const heldBefore = await heldNow();
  const fitSteps = [];
  const sampleFit = async (step, act, targetOf, { maximised = false } = {}) => {
    const beforeView = await viewOf(), before = beforeView.centre;
    const started = Date.now();
    await act();
    // Sample once the size fits and the centre has stopped moving, or when the 500 ms budget is spent, so the
    // keep-centre adjustment has applied before the shift is read.
    const samples = [];
    const sample = async () => {
      const view = await viewOf();
      const now = { ms: Date.now() - started, size: await diagramSize(), target: await targetOf(), ...view };
      samples.push(now);
      return now;
    };
    let now = await sample(), last = null;
    const fits = () => Math.abs(now.size.w - now.target.w) <= 1 && Math.abs(now.size.h - now.target.h) <= 1;
    while (Date.now() - started < fitBoundMs && !(fits() && last && Math.hypot(now.centre.x - last.x, now.centre.y - last.y) < 0.5)) {
      await pause(30);
      last = now.centre;
      now = await sample();
    }
    const { size, target, centre: after } = now;
    const elapsedMs = Date.now() - started;
    const check = checkFit({ elapsedMs, size, target, centreShift: Math.hypot(after.x - before.x, after.y - before.y) });
    const geometry = maximised ? await maximisedGeometry() : null;
    const layout = geometry ? checkMaximisedLayout(geometry.layout) : { ok: true, reasons: [] };
    const held = checkHeld(heldBefore, await heldNow());
    const heldOk = held.ok && held.missing.length === 0;
    fitSteps.push({ step, elapsedMs, size, target, layout: geometry?.layout ?? null, held: { moved: held.moved, missing: held.missing },
      before: beforeView, samples,
      ok: check.ok && layout.ok && heldOk,
      reasons: [...check.reasons, ...layout.reasons, ...held.reasons, ...(held.missing.length ? [held.missing.length + ' held node(s) missing'] : [])] });
  };
  const maximise = () => page.getByRole('button', { name: 'Maximise', exact: true }).click();
  const restore = () => page.getByRole('button', { name: 'Restore', exact: true }).click();
  const resize = (width, height) => () => page.setViewportSize({ width, height });
  const desktop = await diagramSize();
  await sampleFit('maximise at 1280x800', maximise, maximisedTarget, { maximised: true });
  await sampleFit('resize to 375x812 while maximised', resize(375, 812), maximisedTarget, { maximised: true });
  await sampleFit('resize back to 1280x800 while maximised', resize(1280, 800), maximisedTarget, { maximised: true });
  await sampleFit('restore at 1280x800', restore, async () => desktop);
  await page.setViewportSize({ width: 375, height: 812 });
  const phone = await diagramSize();
  await sampleFit('maximise at 375x812', maximise, maximisedTarget, { maximised: true });
  await sampleFit('restore at 375x812', restore, async () => phone);
  report.samples.maximise = { dragged, steps: fitSteps };
  const fitProblems = fitSteps.filter(item => !item.ok).map(item => 'After ' + item.step + ': ' + item.reasons.join(', '));
  if (fitProblems.length) {
    result('FAIL', 'measure maximise fit', 'the diagram fills the window within 1 px and 500 ms at desktop and phone widths, keeping its centre and held nodes', fitProblems.join('; '));
    errors.push(new Error(fitProblems[0]));
  } else {
    pass('measure maximise fit', 'the diagram fills the window within 1 px and 500 ms at desktop and phone widths, keeping its centre and held nodes',
      fitSteps.map(item => item.step + ' ' + item.elapsedMs + ' ms').join('; '));
  }
  await evidence('expansion-report.json', report);
}

// Q1 and Q9 on the reference large fixture. Saves a temporary personal arrangement of the entry entity holding every
// node drawn when automatic expansion stops at 1280x800, with the view at that moment. Then five times, alternating,
// opens the entry entity automatically and the arrangement by its link, each in a fresh page load, timing navigation
// to the first view. Each opening by link checks fidelity after the first page draws and after expansion stops; one
// more opening by link is maximised before both checks. The arrangement is deleted at the end.
export async function measureArrangement({ page, origin, run, stage, pass, result, evidence, errors }) {
  const url = origin + '/graph/' + encode(start) + '?direction=outgoing';
  const report = { units: { time: 'milliseconds', position: 'graph units' }, viewport: { width: 1280, height: 800 } };
  const firstDrawn = () => until('the first draw', async () => {
    const now = await metrics(page);
    return now?.firstViewMs !== null && now?.firstViewMs !== undefined && now;
  });
  // Expansion has stopped and its last pages have been drawn when the stop mark is set and the node count holds.
  const stopped = async () => {
    await until('a stop mark', async () => (await metrics(page))?.stopReason);
    let last = -1, since = Date.now();
    await until('the drawn graph to go quiet', async () => {
      const count = Object.keys((await withDiagram(page, 'modelPositions')) ?? {}).length;
      if (count !== last) { last = count; since = Date.now(); return false; }
      return Date.now() - since >= 800;
    });
    return metrics(page);
  };
  const drawnNodes = async () => Object.fromEntries(Object.entries((await withDiagram(page, 'modelPositions')) ?? {})
    .filter(([id]) => id.startsWith('n:')));

  stage('save an arrangement of the entry entity at the expansion stop');
  await page.setViewportSize({ width: 1280, height: 800 });
  let session = { page, authorization: await graphAuthorization(page, () => page.goto(url)) };
  await page.locator('[data-graph-diagram]').waitFor();
  await firstDrawn();
  const seedStop = await stopped();
  const saved = await drawnNodes();
  const savedView = await withDiagram(page, 'captureView');
  const arrangement = await seedArrangement(session, { run, focus: start, positions: saved, view: savedView });
  report.saved = { stopReason: seedStop.stopReason, held: arrangement.held, view: savedView, saveMs: arrangement.saveMs };
  const link = arrangementUrl(origin, arrangement.id);

  try {
    const automaticMs = [], arrangementMs = [], allSavedDrawnMs = [], fidelity = [];
    const check = async (label, positions, { complete }) => {
      const result = checkFidelity(saved, positions, savedView, await withDiagram(page, 'captureView'));
      const reasons = [...result.reasons, ...(complete && result.missing.length ? [result.missing.length + ' saved entities are not drawn'] : [])];
      fidelity.push({ step: label, ok: reasons.length === 0, moved: result.moved.length, missing: result.missing.length,
        centreShift: result.centreShift, zoomChange: result.zoomChange, reasons });
    };
    const openByLink = async (label, { maximise = false } = {}) => {
      await page.goto(link);
      await page.locator('[data-graph-diagram]').waitFor();
      const first = await firstDrawn();
      if (maximise) {
        await page.getByRole('button', { name: 'Maximise', exact: true }).click();
        await pause(fitBoundMs + 100);
      }
      // The first page's positions as drawn, read at the first view; maximising does not move graph positions.
      await check(label + ' after the first page draws', maximise ? await drawnNodes() : first.firstPagePositions ?? {}, { complete: false });
      await until('every saved entity to be drawn', async () => {
        const drawn = await withDiagram(page, 'modelPositions');
        return drawn && Object.keys(saved).every(id => drawn[id]);
      });
      allSavedDrawnMs.push(await page.evaluate(() => performance.now()));
      await stopped();
      await check(label + ' after expansion stops', await drawnNodes(), { complete: true });
      return first.firstViewMs;
    };

    for (let sample = 0; sample < firstViewSamples; sample++) {
      stage('time automatic and arrangement first views, sample ' + (sample + 1));
      await page.goto(url);
      await page.locator('[data-graph-diagram]').waitFor();
      automaticMs.push((await firstDrawn()).firstViewMs);
      arrangementMs.push(await openByLink('open ' + (sample + 1) + ' at 1280x800'));
    }
    stage('check arrangement fidelity maximised');
    await openByLink('open maximised at 1280x800', { maximise: true });

    const firstView = checkFirstView(arrangementMs, automaticMs);
    report.firstView = { automaticMs, arrangementMs, automaticMedianMs: firstView.automaticMedianMs,
      arrangementMedianMs: firstView.arrangementMedianMs, ratio: firstView.ratio,
      // Reported without a target (Q1): polled every 100 ms, so up to 100 ms late.
      allSavedDrawnMs };
    report.fidelity = fidelity;
    if (firstView.ok) {
      pass('measure arrangement first view', 'arrangement median within 10% of the automatic median over five samples',
        Math.round(firstView.arrangementMedianMs) + ' ms against ' + Math.round(firstView.automaticMedianMs) + ' ms (ratio ' + firstView.ratio?.toFixed(3) +
        '); save of ' + arrangement.held + ' positions ' + Math.round(arrangement.saveMs) + ' ms; every saved entity drawn after a median ' +
        Math.round(median(allSavedDrawnMs)) + ' ms (reported without a target)');
    } else {
      result('FAIL', 'measure arrangement first view', 'arrangement median within 10% of the automatic median over five samples', firstView.reasons.join('; '));
      errors.push(new Error(firstView.reasons[0]));
    }
    const fidelityProblems = fidelity.filter(item => !item.ok).map(item => 'After ' + item.step + ': ' + item.reasons.join(', '));
    if (fidelityProblems.length) {
      result('FAIL', 'measure arrangement fidelity', 'saved positions and centre within 1 unit and zoom within 1%, normal and maximised', fidelityProblems.join('; '));
      errors.push(new Error(fidelityProblems[0]));
    } else {
      pass('measure arrangement fidelity', 'saved positions and centre within 1 unit and zoom within 1%, normal and maximised',
        fidelity.length + ' checks of ' + arrangement.held + ' held entities, largest centre shift ' +
        Math.max(...fidelity.map(item => item.centreShift ?? 0)).toFixed(3) + ' units');
    }
  } finally {
    stage('delete the temporary arrangement');
    // A fresh token, so a long run does not expire the cleanup.
    session = { page, authorization: await graphAuthorization(page, () => page.goto(url)).catch(() => session.authorization) };
    await removeArrangement(session, arrangement);
    await evidence('arrangement-report.json', report);
  }
}
