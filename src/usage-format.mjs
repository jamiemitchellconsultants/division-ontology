// Usage projection format, version 1 (feature #441, ADR 0060). Pure functions: no file or git access.
import { createHash } from 'node:crypto';

/** The projection's file name under dist/. */
export const USAGE_FILE = 'usage.json';
/** The only format version this module writes and accepts. */
export const USAGE_SCHEMA_VERSION = 1;
/** The Ontology Kit schema namespace used for kinds, relationships and design statuses. */
export const KIT = 'https://ontology-kit.dev/schema#';
/** Node kinds that make an assertion usage evidence (U1). */
export const USAGE_KINDS = Object.freeze(['system', 'component', 'dependency', 'deployment-resource', 'decision'].map((kind) => KIT + kind));
/** Every SourceUsageStatus. */
export const STATUSES = Object.freeze(['available', 'unavailable', 'invalid', 'not-published']);
/** The reason codes each status may carry; available carries none. */
export const REASONS = Object.freeze({
  available: Object.freeze([]),
  unavailable: Object.freeze(['graph-not-enabled', 'graph-absent', 'source-not-readable']),
  invalid: Object.freeze(['graph-invalid']),
  'not-published': Object.freeze(['consent-absent', 'consent-invalid']),
});
/** Evidence roles, as the C4 graph loader normalises them. */
export const ROLES = Object.freeze(['implementation', 'test', 'selected-document', 'ontology', 'deployment']);

const byCodepoint = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const COMMIT = /^[0-9a-f]{40}$/;
const SHA256 = /^[0-9a-f]{64}$/;
const BLOB = /^(?:[0-9a-f]{40}|[0-9a-f]{64})$/;
const LEFT_OUT_KEYS = ['inferred', 'noUsageKind', 'noCoveredEvidence'];

/**
 * The usage of a source whose usage is not published.
 * @param {'consent-absent'|'consent-invalid'} reason Why it is not published.
 * @returns {object} A Usage with no records.
 */
export function notPublished(reason = 'consent-absent') {
  return { status: 'not-published', reason, leftOut: null, nodes: [], records: [] };
}

function evidenceKey(e) { return [e.path, String(e.startLine).padStart(12, '0'), String(e.endLine).padStart(12, '0'), e.role]; }
function compareEvidence(a, b) {
  const left = evidenceKey(a), right = evidenceKey(b);
  for (let i = 0; i < left.length; i++) { const c = byCodepoint(left[i], right[i]); if (c) return c; }
  return 0;
}

function orderedEvidence(e) {
  return { path: e.path, startLine: e.startLine, endLine: e.endLine, blobId: e.blobId, lineCount: e.lineCount, role: e.role };
}

function orderedRecord(r) {
  const evidence = r.evidence.map(orderedEvidence).sort(compareEvidence);
  if (r.type === 'decision') return { type: 'decision', id: r.id, evidence };
  return { type: 'assertion', id: r.id, subject: r.subject, relationship: r.relationship, object: r.object, basis: r.basis, evidence };
}

function orderedNode(n) {
  return { iri: n.iri, label: n.label, kind: n.kind, denotes: n.denotes ?? null, designStatus: n.designStatus ?? null };
}

function orderedSource({ id, origin, url, commit, stale, usage }) {
  return {
    id, origin, url, commit, stale,
    status: usage.status,
    reason: usage.reason,
    leftOut: usage.leftOut === null ? null : { inferred: usage.leftOut.inferred, noUsageKind: usage.leftOut.noUsageKind, noCoveredEvidence: usage.leftOut.noCoveredEvidence },
    nodes: usage.nodes.map(orderedNode).sort((a, b) => byCodepoint(a.iri, b.iri)),
    records: usage.records.map(orderedRecord).sort((a, b) => byCodepoint(a.id, b.id)),
  };
}

/**
 * Builds the projection object in ADR 0060's key and sort order.
 * @param {{namespace: string, catalogJson: string, sources: object[]}} input The division namespace,
 *   the exact dist/catalog.json text this build wrote, and one UsageEntry per source.
 * @returns {object} The projection.
 */
export function assembleProjection({ namespace, catalogJson, sources }) {
  return {
    schemaVersion: USAGE_SCHEMA_VERSION,
    division: { namespace },
    catalog: { sha256: createHash('sha256').update(catalogJson, 'utf8').digest('hex') },
    sources: sources.map(orderedSource).sort((a, b) => byCodepoint(a.id, b.id)),
  };
}

/**
 * Serialises a projection exactly as dist/usage.json is written.
 * @param {object} projection An assembled projection.
 * @returns {string} Two-space JSON with a final newline.
 */
export function serializeProjection(projection) {
  return `${JSON.stringify(projection, null, 2)}\n`;
}

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = (value) => typeof value === 'string' && value.length > 0;
const isCount = (value) => Number.isSafeInteger(value) && value >= 0;
const isLine = (value) => Number.isSafeInteger(value) && value >= 1;

function exactKeys(value, keys, where, problems) {
  if (!isObject(value)) { problems.push(`${where} must be an object`); return false; }
  for (const key of Object.keys(value)) if (!keys.includes(key)) problems.push(`${where} has unknown field ${key}`);
  for (const key of keys) if (!Object.hasOwn(value, key)) problems.push(`${where} has no ${key}`);
  const actual = Object.keys(value).filter((key) => keys.includes(key));
  if (actual.length === keys.length && actual.some((key, i) => key !== keys[i])) problems.push(`${where} fields are not in order ${keys.join(', ')}`);
  return true;
}

function sorted(values, key, where, problems) {
  for (let i = 1; i < values.length; i++) if (byCodepoint(key(values[i - 1]), key(values[i])) >= 0) { problems.push(`${where} is not sorted and unique`); return; }
}

function validateEvidence(e, where, problems) {
  if (!exactKeys(e, ['path', 'startLine', 'endLine', 'blobId', 'lineCount', 'role'], where, problems)) return;
  if (!isText(e.path)) problems.push(`${where}.path must be text`);
  if (!isLine(e.startLine) || !isLine(e.endLine) || e.endLine < e.startLine) problems.push(`${where} has an invalid line range`);
  if (!isCount(e.lineCount) || (isLine(e.endLine) && e.endLine > e.lineCount)) problems.push(`${where}.lineCount must be at least endLine`);
  if (typeof e.blobId !== 'string' || !BLOB.test(e.blobId)) problems.push(`${where}.blobId must be a git object id`);
  if (!ROLES.includes(e.role)) problems.push(`${where}.role must be one of ${ROLES.join(', ')}`);
}

function validateRecord(r, nodeIris, where, problems) {
  if (!isObject(r)) { problems.push(`${where} must be an object`); return []; }
  const keys = r.type === 'decision' ? ['type', 'id', 'evidence'] : ['type', 'id', 'subject', 'relationship', 'object', 'basis', 'evidence'];
  if (r.type !== 'decision' && r.type !== 'assertion') problems.push(`${where}.type must be assertion or decision`);
  if (!exactKeys(r, keys, where, problems)) return [];
  if (!isText(r.id)) problems.push(`${where}.id must be an IRI`);
  const named = r.type === 'decision' ? [r.id] : [r.subject, r.object];
  if (r.type === 'assertion') {
    if (!isText(r.relationship)) problems.push(`${where}.relationship must be an IRI`);
    if (r.basis !== 'direct') problems.push(`${where}.basis must be direct`);
  }
  for (const iri of named) if (!nodeIris.has(iri)) problems.push(`${where} names ${iri}, which is not in nodes`);
  if (!Array.isArray(r.evidence) || r.evidence.length === 0) problems.push(`${where}.evidence must be a non-empty array`);
  else {
    r.evidence.forEach((e, i) => validateEvidence(e, `${where}.evidence[${i}]`, problems));
    for (let i = 1; i < r.evidence.length; i++) if (compareEvidence(r.evidence[i - 1], r.evidence[i]) >= 0) { problems.push(`${where}.evidence is not sorted and unique`); break; }
  }
  return named;
}

function validateSource(s, where, problems) {
  const keys = ['id', 'origin', 'url', 'commit', 'stale', 'status', 'reason', 'leftOut', 'nodes', 'records'];
  if (!exactKeys(s, keys, where, problems)) return;
  if (typeof s.id !== 'string' || !/^[\w.-]+\/[\w.-]+$/.test(s.id)) problems.push(`${where}.id must be owner/name`);
  if (s.origin !== 'registered' && s.origin !== 'granted') problems.push(`${where}.origin must be registered or granted`);
  if (!isText(s.url)) problems.push(`${where}.url must be text`);
  if (typeof s.commit !== 'string' || !COMMIT.test(s.commit)) problems.push(`${where}.commit must be a full commit`);
  if (typeof s.stale !== 'boolean') problems.push(`${where}.stale must be a boolean`);
  if (s.stale && s.origin !== 'granted') problems.push(`${where} is stale but not granted`);
  if (!STATUSES.includes(s.status)) problems.push(`${where}.status must be one of ${STATUSES.join(', ')}`);
  else if (s.status === 'available' ? s.reason !== null : !REASONS[s.status].includes(s.reason)) problems.push(`${where}.reason ${JSON.stringify(s.reason)} does not fit status ${s.status}`);
  if (s.leftOut !== null && exactKeys(s.leftOut, LEFT_OUT_KEYS, `${where}.leftOut`, problems)) {
    for (const key of LEFT_OUT_KEYS) if (!isCount(s.leftOut[key])) problems.push(`${where}.leftOut.${key} must be a count`);
  }
  if (s.leftOut !== null && s.status !== 'available') problems.push(`${where}.leftOut must be null unless status is available`);
  if (!Array.isArray(s.nodes) || !Array.isArray(s.records)) { problems.push(`${where}.nodes and records must be arrays`); return; }
  if (s.status !== 'available' && (s.nodes.length || s.records.length)) problems.push(`${where} has records but status ${s.status}`);
  const nodeIris = new Set();
  s.nodes.forEach((n, i) => {
    const at = `${where}.nodes[${i}]`;
    if (!exactKeys(n, ['iri', 'label', 'kind', 'denotes', 'designStatus'], at, problems)) return;
    if (!isText(n.iri) || typeof n.label !== 'string' || !isText(n.kind)) problems.push(`${at} needs iri, label and kind`);
    if (n.denotes !== null && !isText(n.denotes)) problems.push(`${at}.denotes must be an IRI or null`);
    if (n.designStatus !== null && !isText(n.designStatus)) problems.push(`${at}.designStatus must be an IRI or null`);
    nodeIris.add(n.iri);
  });
  sorted(s.nodes, (n) => n?.iri ?? '', `${where}.nodes`, problems);
  const used = new Set();
  s.records.forEach((r, i) => { for (const iri of validateRecord(r, nodeIris, `${where}.records[${i}]`, problems)) used.add(iri); });
  sorted(s.records, (r) => r?.id ?? '', `${where}.records`, problems);
  for (const iri of nodeIris) if (!used.has(iri)) problems.push(`${where}.nodes has ${iri}, which no record names`);
}

/**
 * Checks a parsed projection against the closed version 1 format.
 * @param {unknown} value The parsed dist/usage.json.
 * @returns {string[]} Every problem found; empty when the projection is valid.
 */
export function validateProjection(value) {
  const problems = [];
  if (!exactKeys(value, ['schemaVersion', 'division', 'catalog', 'sources'], 'projection', problems)) return problems;
  if (value.schemaVersion !== USAGE_SCHEMA_VERSION) problems.push(`schemaVersion must be ${USAGE_SCHEMA_VERSION}`);
  if (exactKeys(value.division, ['namespace'], 'division', problems) && !/^https?:\/\//.test(value.division.namespace ?? '')) problems.push('division.namespace must be an HTTP IRI');
  if (exactKeys(value.catalog, ['sha256'], 'catalog', problems) && !SHA256.test(value.catalog.sha256 ?? '')) problems.push('catalog.sha256 must be 64 lowercase hex characters');
  if (!Array.isArray(value.sources)) { problems.push('sources must be an array'); return problems; }
  value.sources.forEach((s, i) => validateSource(s, `sources[${i}]`, problems));
  sorted(value.sources, (s) => s?.id ?? '', 'sources', problems);
  return problems;
}

/**
 * Assembles, validates and serialises the projection. A projection that fails its own validation is a builder bug.
 * @param {{namespace: string, catalogJson: string, sources: object[]}} input As for assembleProjection.
 * @returns {string} The dist/usage.json text.
 * @throws {Error} When the assembled projection is not valid version 1.
 */
export function renderUsage(input) {
  const projection = assembleProjection(input);
  const problems = validateProjection(projection);
  if (problems.length) throw new Error(`usage projection is invalid: ${problems.join('; ')}`);
  return serializeProjection(projection);
}
