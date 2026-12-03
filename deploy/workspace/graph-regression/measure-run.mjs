import assert from 'node:assert/strict';
import { checkDragGap, checkFit, checkHeld, checkResponseTime, checkStability, checkStop, coverage, dragBoundMs, fitBoundMs, responseBoundMs } from './measure.mjs';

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
  const dragThree = async fresh => {
    const dragged = [];
    const ids = fresh ? ((await withDiagram(page, 'inspectState'))?.nodes ?? []).map(node => node.id) : heldIds;
    for (const id of ids) {
      const spot = await withDiagram(page, 'renderedPosition', id);
      if (!spot || spot.x < 40 || spot.y < 40 || spot.x > dragBox.width - 40 || spot.y > dragBox.height - 40) continue;
      await page.mouse.move(dragBox.x + spot.x, dragBox.y + spot.y);
      await page.mouse.down();
      await page.mouse.move(dragBox.x + spot.x + 60, dragBox.y + spot.y + 40, { steps: 8 });
      await page.mouse.up();
      dragged.push(id);
      if (dragged.length === 3) break;
    }
    return dragged;
  };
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
  const dragPick = positions => Object.fromEntries(heldIds.filter(id => positions[id]).map(id => [id, positions[id]]));
  const lateGap = (await metrics(page))?.longestDragGapMs ?? 0;
  const pick = dragPick;
  const held = pick(await withDiagram(page, 'modelPositions'));
  const dragGap = checkDragGap(Math.max(earlyGap, lateGap));
  const heldChecks = [];
  const settle = quiet;
  const record = async (step, { requirePresent = false } = {}) => {
    const after = pick(await withDiagram(page, 'modelPositions'));
    const check = checkHeld(held, after);
    const present = Object.keys(held).length - check.missing.length;
    // At least one held node has to load again here, or the step proves nothing about held positions.
    const ok = check.ok && (!requirePresent || present > 0);
    heldChecks.push({ step, ok, moved: check.moved, missing: check.missing, present,
      reasons: [...check.reasons, ...(ok || !check.ok ? [] : ['no held node loaded again'])] });
    return check;
  };
  const direction = page.getByLabel('Direction', { exact: true });
  await page.locator('[data-graph-follow]').first().click();
  await settle();
  await record('follow');
  await page.getByRole('button', { name: 'Back', exact: true }).click();
  await settle();
  await record('back');
  await direction.selectOption('incoming');
  await settle();
  await record('direction changed');
  await direction.selectOption('outgoing');
  await settle();
  await record('direction restored', { requirePresent: true });
  // B6 ends held positions when the reader leaves the page, so there is no browser reload here. The restart that
  // Back causes after a direction change ("Back reloaded the view") starts a new exploration instead.
  await page.locator('[data-graph-follow]').first().click();
  await settle();
  await record('follow before the restart');
  await direction.selectOption('incoming');
  await settle();
  await record('direction changed after following');
  await page.getByRole('button', { name: 'Back', exact: true }).click();
  await page.getByText('The view was reloaded.', { exact: true }).waitFor();
  await settle();
  await record('back reloaded the view');
  report.samples.held = { dragged: heldIds, redragged: lateDrag, expandingAtFirstDrag, reachedCap, loadedAtCap, cap, longestDragGapMs: dragGap.maximum, dragBoundMs, steps: heldChecks };
  const heldProblems = [...(heldIds.length === 3 ? [] : ['Only ' + heldIds.length + ' nodes could be dragged']),
    ...(expandingAtFirstDrag ? [] : ['Expansion had already stopped before the first drag']),
    ...(reachedCap && lateDrag.length === heldIds.length ? [] : ['The loaded graph did not reach the cap (' + loadedAtCap + ' of ' + cap + ' nodes) or the nodes could not be dragged again at the cap']),
    ...dragGap.reasons, ...heldChecks.filter(item => !item.ok).map(item => 'After ' + item.step + ': ' + item.reasons.join(', ') +
      (item.moved.length ? ' (moved: ' + item.moved.join(', ') + ')' : ''))];
  if (heldProblems.length) {
    result('FAIL', 'measure held positions', 'three dragged nodes held within 1 unit and drag gaps within ' + dragBoundMs + ' ms', heldProblems.join('; '));
    errors.push(new Error(heldProblems[0]));
  } else {
    pass('measure held positions', 'three dragged nodes held within 1 unit and drag gaps within ' + dragBoundMs + ' ms',
      heldChecks.length + ' steps held (' + heldChecks.map(item => item.step + ' ' + item.present + '/' + heldIds.length + ' present').join('; ') +
      '), longest drag gap ' + Math.round(dragGap.maximum) + ' ms');
  }
  stage('measure the maximised frame fills the window, a phone width and the restored page');
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto(url);
  await page.locator('[data-graph-diagram]').waitFor();
  await until('the first draw', async () => (await metrics(page))?.firstViewMs !== null && (await metrics(page)));
  const diagramSize = () => page.evaluate(() => {
    const host = document.querySelector('[data-graph-diagram]');
    return { w: host.clientWidth, h: host.clientHeight };
  });
  // The centre of the view in graph units at the current zoom, so a shift can be reported in pixels.
  const centreOf = async () => {
    const state = await withDiagram(page, 'inspectState');
    return { x: (state.extent.x1 + state.extent.x2) / 2 * state.zoom, y: (state.extent.y1 + state.extent.y2) / 2 * state.zoom };
  };
  // The diagram fills what the frame leaves, but never less than the window height less about 6rem of toolbar (B25).
  const maximisedTarget = () => page.evaluate(() => {
    const frame = document.querySelector('.graph-explorer');
    const host = document.querySelector('[data-graph-diagram]');
    const style = getComputedStyle(frame), hostStyle = getComputedStyle(host);
    const outer = element => {
      const box = getComputedStyle(element);
      return element.offsetHeight + parseFloat(box.marginTop) + parseFloat(box.marginBottom);
    };
    const others = [...frame.children].filter(child => child !== host).reduce((sum, child) => sum + outer(child), 0);
    const leftover = frame.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom) - others -
      parseFloat(hostStyle.marginTop) - parseFloat(hostStyle.marginBottom);
    const floor = window.innerHeight - 6 * parseFloat(getComputedStyle(document.documentElement).fontSize);
    return {
      w: frame.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight) - parseFloat(hostStyle.marginLeft) - parseFloat(hostStyle.marginRight),
      h: Math.max(floor, leftover)
    };
  });
  const fitSteps = [];
  const sampleFit = async (step, act, targetOf) => {
    const before = await centreOf();
    const started = Date.now();
    await act();
    // Sample once the size fits and the centre has stopped moving, or when the 500 ms budget is spent, so the
    // keep-centre adjustment has applied before the shift is read.
    let size = await diagramSize(), target = await targetOf(), after = await centreOf(), last = null;
    const fits = () => Math.abs(size.w - target.w) <= 1 && Math.abs(size.h - target.h) <= 1;
    while (Date.now() - started < fitBoundMs && !(fits() && last && Math.hypot(after.x - last.x, after.y - last.y) < 0.5)) {
      await pause(30);
      last = after;
      size = await diagramSize();
      target = await targetOf();
      after = await centreOf();
    }
    const elapsedMs = Date.now() - started;
    const check = checkFit({ elapsedMs, size, target, centreShift: Math.hypot(after.x - before.x, after.y - before.y) });
    fitSteps.push({ step, elapsedMs, size, target, ...check });
  };
  const normal = await diagramSize();
  await sampleFit('maximise at 1280x800', () => page.getByRole('button', { name: 'Maximise', exact: true }).click(), maximisedTarget);
  await sampleFit('resize to 375x812 while maximised', () => page.setViewportSize({ width: 375, height: 812 }), maximisedTarget);
  await page.setViewportSize({ width: 1280, height: 800 });
  await sampleFit('restore', () => page.getByRole('button', { name: 'Restore', exact: true }).click(), async () => normal);
  report.samples.maximise = { steps: fitSteps };
  const fitProblems = fitSteps.filter(item => !item.ok).map(item => 'After ' + item.step + ': ' + item.reasons.join(', '));
  if (fitProblems.length) {
    result('FAIL', 'measure maximise fit', 'the diagram fills its frame within 1 px and 500 ms, keeping its centre', fitProblems.join('; '));
    errors.push(new Error(fitProblems[0]));
  } else {
    pass('measure maximise fit', 'the diagram fills its frame within 1 px and 500 ms, keeping its centre',
      fitSteps.map(item => item.step + ' ' + item.elapsedMs + ' ms').join('; '));
  }
  await evidence('expansion-report.json', report);
}
