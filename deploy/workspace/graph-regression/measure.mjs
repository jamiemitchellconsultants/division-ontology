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
