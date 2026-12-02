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
