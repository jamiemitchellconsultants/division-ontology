export const responseBoundMs = 500;

export function coverage({ area, nodes }) {
  const width = (area.x2 - area.x1) / 3;
  const height = (area.y2 - area.y1) / 3;
  const cell = (value, low, size) => Math.min(2, Math.max(0, Math.floor((value - low) / size)));
  const inside = nodes.filter(node => node.x >= area.x1 && node.x <= area.x2 && node.y >= area.y1 && node.y <= area.y2);
  const occupied = new Set(inside.map(node => cell(node.x, area.x1, width) + ',' + cell(node.y, area.y1, height)));
  return {
    inside: inside.length,
    occupied: occupied.size,
    occupancy: occupied.size / 9,
    uncovered: inside.filter(node => node.expansion === 'Unexpanded').map(node => node.id)
  };
}

export function checkStop(stop, report) {
  if (stop === 'Covered') {
    return report.uncovered.length === 0
      ? { ok: true, reasons: [] }
      : { ok: false, reasons: ['Covered stop with ' + report.uncovered.length + ' unexpanded node(s) inside the expansion area'] };
  }
  if (stop === 'CapReached') return { ok: true, reasons: [] };
  return { ok: false, reasons: ['Unexpected stop reason ' + stop] };
}

export function checkResponseTime(gapsMs) {
  if (!gapsMs?.length) return { ok: false, maximum: null, reasons: ['No input samples were recorded'] };
  const maximum = Math.max(...gapsMs);
  return maximum > responseBoundMs
    ? { ok: false, maximum, reasons: ['Input-to-frame gap ' + maximum + ' ms exceeds ' + responseBoundMs + ' ms'] }
    : { ok: true, maximum, reasons: [] };
}

export function checkStability(first, now) {
  const missing = [], moved = [];
  for (const [id, spot] of Object.entries(first)) {
    const current = now[id];
    if (!current) missing.push(id);
    else if (current.x !== spot.x || current.y !== spot.y) moved.push(id);
  }
  const ok = missing.length === 0 && moved.length === 0 && Object.keys(first).length > 0;
  return { ok, missing, moved, reasons: ok ? [] : ['First-page positions changed or were omitted'] };
}

export const heldToleranceUnits = 1;
export const dragBoundMs = 200;

// B6 promises held positions only to entities that load again, so a held node that is absent is reported as
// missing and does not fail the check. Only a held node that is present somewhere else fails it.
export function checkHeld(before, after) {
  const moved = [], missing = [];
  for (const [id, spot] of Object.entries(before)) {
    const current = after[id];
    if (!current) missing.push(id);
    else if (Math.hypot(current.x - spot.x, current.y - spot.y) > heldToleranceUnits) moved.push(id);
  }
  const none = Object.keys(before).length === 0;
  const reasons = [...(none ? ['No held nodes were recorded before the step'] : []),
    ...(moved.length ? [moved.length + ' held node(s) moved by more than ' + heldToleranceUnits + ' unit'] : [])];
  return { ok: reasons.length === 0, moved, missing, reasons };
}

export function checkDragGap(ms) {
  return typeof ms === 'number' && ms > 0 && ms <= dragBoundMs
    ? { ok: true, maximum: ms, reasons: [] }
    : { ok: false, maximum: ms ?? null, reasons: [typeof ms === 'number' && ms > 0 ? 'Drag-to-frame gap ' + ms + ' ms exceeds ' + dragBoundMs + ' ms' : 'No drag gap was recorded, so no drag was observed'] };
}

export const fitToleranceUnits = 1;
export const fitBoundMs = 500;

// Q8: after Maximise, a resize or Restore the diagram fills its target within 1 px and the centre of the view
// has moved by at most 1 px, within 500 ms.
export function checkFit({ elapsedMs, size, target, centreShift }) {
  const reasons = [
    ...(elapsedMs <= fitBoundMs ? [] : ['Fit took ' + elapsedMs + ' ms, over ' + fitBoundMs + ' ms']),
    ...(Math.abs(size.w - target.w) <= fitToleranceUnits && Math.abs(size.h - target.h) <= fitToleranceUnits ? []
      : ['Size ' + size.w + 'x' + size.h + ' differs from ' + target.w + 'x' + target.h + ' by more than ' + fitToleranceUnits + ' px']),
    ...(centreShift <= fitToleranceUnits ? [] : ['The centre moved by ' + centreShift + ' px, over ' + fitToleranceUnits + ' px'])];
  return { ok: reasons.length === 0, reasons };
}

// Q8 and B25/B26: while maximised the frame covers the window, and the diagram runs from the bottom of the controls
// above it (their margin box, plus the diagram's own top margin) down to the window's bottom less the frame's bottom
// padding. Every target comes from the measured layout, not from the stylesheet's numbers.
export function checkMaximisedLayout({ viewport, frame, framePaddingBottom, controlsBottom, diagramMarginTop, diagram }) {
  const near = (actual, expected) => Math.abs(actual - expected) <= fitToleranceUnits;
  const covers = near(frame.top, 0) && near(frame.left, 0) && near(frame.right, viewport.width) && near(frame.bottom, viewport.height);
  const bottom = viewport.height - framePaddingBottom, top = controlsBottom + diagramMarginTop;
  const reasons = [
    ...(covers ? [] : ['The frame (' + [frame.top, frame.left, frame.right, frame.bottom].join(', ') + ') does not cover the ' +
      viewport.width + 'x' + viewport.height + ' window']),
    ...(near(diagram.bottom, bottom) ? [] : ['The diagram bottom ' + diagram.bottom + ' is not at ' + bottom + ', the window less the frame padding']),
    ...(near(diagram.top, top) ? [] : ['The diagram top ' + diagram.top + ' is not at ' + top + ', the bottom of the controls above it'])];
  return { ok: reasons.length === 0, reasons };
}

// Comparisons at an exact limit (1.1 x 100, a 0.6/0.8 offset, 2.02 / 2) must not fail on floating-point rounding.
const slack = 1e-9;
export const firstViewSamples = 5;
export const firstViewTolerance = 0.10;

export function median(values) {
  const sorted = [...values].sort((a, b) => a - b), middle = Math.floor(sorted.length / 2);
  return sorted.length % 2 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
}

// Q1: the median time to the first view of an arrangement is no more than 10% over the median automatic first view
// of the same entity in the same run, each from at least five samples.
export function checkFirstView(arrangementMs, automaticMs) {
  const valid = samples => Array.isArray(samples) && samples.length >= firstViewSamples &&
    samples.every(ms => typeof ms === 'number' && Number.isFinite(ms) && ms >= 0);
  if (!valid(arrangementMs) || !valid(automaticMs)) {
    return { ok: false, arrangementMedianMs: null, automaticMedianMs: null, ratio: null,
      reasons: ['Q1 needs at least ' + firstViewSamples + ' (five) timed samples of each first view'] };
  }
  const arrangementMedianMs = median(arrangementMs), automaticMedianMs = median(automaticMs);
  const limit = automaticMedianMs * (1 + firstViewTolerance);
  const ratio = automaticMedianMs > 0 ? arrangementMedianMs / automaticMedianMs : null;
  const ok = arrangementMedianMs <= limit + slack;
  return { ok, arrangementMedianMs, automaticMedianMs, ratio,
    reasons: ok ? [] : ['Arrangement median ' + arrangementMedianMs + ' ms is over ' + Math.round(limit * 100) / 100 +
      ' ms, 10% over the automatic median ' + automaticMedianMs + ' ms'] };
}

export const fidelityToleranceUnits = 1;
export const zoomTolerance = 0.01;

// Q9: every saved entity that is drawn is within 1 graph unit of its saved position, the graph point at the centre of
// the view is within 1 unit of the saved centre, and the zoom is within 1% of the saved zoom. A saved entity that is
// not drawn (yet, or because it is no longer available) is listed as missing; the caller decides whether that fails.
export function checkFidelity(saved, drawn, savedView, drawnView) {
  const moved = [], missing = [];
  for (const [id, spot] of Object.entries(saved ?? {})) {
    const current = drawn?.[id];
    if (!current) missing.push(id);
    else if (Math.hypot(current.x - spot.x, current.y - spot.y) > fidelityToleranceUnits + slack) moved.push(id);
  }
  const compared = Object.keys(saved ?? {}).length - missing.length;
  const views = savedView && drawnView && [savedView.centreX, savedView.centreY, savedView.zoom, drawnView.centreX,
    drawnView.centreY, drawnView.zoom].every(Number.isFinite) && savedView.zoom > 0;
  const centreShift = views ? Math.hypot(drawnView.centreX - savedView.centreX, drawnView.centreY - savedView.centreY) : null;
  const zoomChange = views ? Math.abs(drawnView.zoom / savedView.zoom - 1) : null;
  const reasons = [
    ...(compared > 0 ? [] : ['No saved entity was drawn']),
    ...(moved.length ? [moved.length + ' saved entit' + (moved.length === 1 ? 'y is' : 'ies are') + ' more than ' +
      fidelityToleranceUnits + ' unit from the saved position'] : []),
    ...(views ? [] : ['The saved or drawn view is missing']),
    ...(views && centreShift > fidelityToleranceUnits + slack ? ['The view centre is ' + centreShift + ' units from the saved centre'] : []),
    ...(views && zoomChange > zoomTolerance + slack ? ['The zoom differs from the saved zoom by ' +
      Math.round(zoomChange * 10000) / 100 + '%'] : [])];
  return { ok: reasons.length === 0, moved, missing, centreShift, zoomChange, reasons };
}

// A run passes only when every step passed: a skipped stage (Q1 and Q9 without write approval) leaves it incomplete.
export function runStatus(steps) {
  if (steps.some(step => step.status === 'FAIL')) return 'fail';
  if (steps.some(step => step.status === 'SKIP')) return 'incomplete';
  return 'pass';
}

// 21 and 22 are reserved for rejected fixture credentials, which the home-lab wrapper retries.
export function runExitCode(status) {
  return { pass: 0, fail: 1, incomplete: 2 }[status];
}
