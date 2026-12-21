// Usage projection for one source (feature #441, ADRs 0061 and 0062): consent, projection from the source graph, and stale carry.
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
import { readAtCommit } from './c4/git.mjs';
import { InfrastructureError } from './errors.mjs';
import { KIT, USAGE_FILE, USAGE_KINDS, USAGE_SCHEMA_VERSION, notPublished } from './usage-format.mjs';

/** The granted source's consent file, at its repository root (ADR 0061). */
export const GRANTED_CONSENT_PATH = '.division-usage.json';
/** The largest granted consent file read, in bytes: the same limit as .division-ontology.json. */
export const GRANTED_CONSENT_MAX_BYTES = 16384;

const DECISION = KIT + 'decision';
const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;

/** Every graph kind the Ontology Kit schema defines; a division may list others (ADR 0064). */
export const KIT_KINDS = ['concept', 'source-file', 'source-symbol', 'test', 'dependency', 'document', 'deployment-resource', 'system', 'component', 'behaviour', 'decision']
  .map((kind) => KIT + kind);

/**
 * The usage kinds a division lists that the Ontology Kit schema does not define, for a build log note.
 * @param {string[]} usageKinds The division's usage kinds.
 * @returns {string[]} The kinds outside the kit schema, in the division's order.
 */
export function kindsOutsideKit(usageKinds) {
  return usageKinds.filter((kind) => !KIT_KINDS.includes(kind));
}

const GRANTED_KEYS = new Set(['schemaVersion', 'publishUsage', 'divisions']);

const typeName = (value) => (value === null ? 'null' : Array.isArray(value) ? 'list' : typeof value);

function consentInvalid(warning) {
  return { ok: false, reason: 'consent-invalid', warnings: [`consent-invalid: ${warning}`] };
}

/**
 * A registered source's consent from its sources.json entry (ADR 0061, amended by ADR 0064, B25).
 * Only the JSON value true gives consent; false or no key is consent-absent; any other value is consent-invalid.
 * @param {object} source The raw sources.json entry.
 * @returns {{ok: true} | {ok: false, reason: 'consent-absent'|'consent-invalid', warnings?: string[]}} The consent,
 *   with build log warnings when the value could not be read as a clear yes or no.
 */
export function registeredConsent(source) {
  const value = source?.publishUsage;
  if (value === true) return { ok: true };
  if (value === false || value === undefined) return { ok: false, reason: 'consent-absent' };
  return consentInvalid(`publishUsage in sources.json must be true or false, not a ${typeName(value)}`);
}

/**
 * Parses a granted source's .division-usage.json text (ADR 0061, amended by ADR 0064, B25, B26).
 * The file gives a clear answer when it is a JSON object with schemaVersion 1 and a boolean publishUsage.
 * An optional divisions list limits consent to the division namespaces it names; other keys are reported
 * and do not change the answer.
 * @param {string|null} text The file text, or null when the file does not exist.
 * @param {{namespace?: string}} [division] The namespace of the division running the build, from division.json.
 * @returns {{ok: true, warnings?: string[]} | {ok: false, reason: 'consent-absent'|'consent-invalid', warnings?: string[]}}
 *   The consent, with build log warnings for anything the build did not use or could not read.
 */
export function parseGrantedConsent(text, { namespace } = {}) {
  if (text === null) return { ok: false, reason: 'consent-absent' };
  let value;
  try { value = JSON.parse(text); } catch { return consentInvalid(`${GRANTED_CONSENT_PATH} is not valid JSON`); }
  if (typeName(value) !== 'object') return consentInvalid(`${GRANTED_CONSENT_PATH} must hold a JSON object, not a ${typeName(value)}`);
  if (value.schemaVersion !== USAGE_SCHEMA_VERSION) return consentInvalid(`${GRANTED_CONSENT_PATH} schemaVersion must be ${USAGE_SCHEMA_VERSION}`);
  if (typeof value.publishUsage !== 'boolean') return consentInvalid(`${GRANTED_CONSENT_PATH} publishUsage must be true or false`);
  const { divisions } = value;
  if (divisions !== undefined && !(Array.isArray(divisions) && divisions.every((entry) => typeof entry === 'string'))) {
    return consentInvalid(`${GRANTED_CONSENT_PATH} divisions must be a list of division namespaces`);
  }
  const warnings = [];
  const unknown = Object.keys(value).filter((key) => !GRANTED_KEYS.has(key)).sort();
  if (unknown.length) warnings.push(`consent: ${GRANTED_CONSENT_PATH} keys not used: ${unknown.join(', ')}`);
  const withWarnings = (consent) => (warnings.length ? { ...consent, warnings } : consent);
  if (!value.publishUsage) return withWarnings({ ok: false, reason: 'consent-absent' });
  if (divisions !== undefined && !divisions.includes(namespace)) {
    warnings.push(`consent-absent: ${GRANTED_CONSENT_PATH} names other divisions, not ${namespace}`);
    return withWarnings({ ok: false, reason: 'consent-absent' });
  }
  return withWarnings({ ok: true });
}

/**
 * Reads a granted source's consent from its verified checkout at the imported commit.
 * @param {{checkout: string, commit: string, git: (args: string[], cwd: string) => string, namespace?: string}} input
 *   The checkout, the commit, a git runner that throws on failure, and the building division's namespace.
 * @returns {{ok: true, warnings?: string[]} | {ok: false, reason: 'consent-absent'|'consent-invalid', warnings?: string[]}} The consent.
 * @throws {Error} When git fails; the caller treats that as an infrastructure failure.
 */
export function readGrantedConsent({ checkout, commit, git, namespace }) {
  const listing = git(['ls-tree', commit, '--', GRANTED_CONSENT_PATH], checkout).trimEnd();
  if (!listing) return parseGrantedConsent(null);
  const match = /^([0-9]{6}) blob ([0-9a-f]+)\t/.exec(listing);
  if (!match || !['100644', '100755'].includes(match[1])) return consentInvalid(`${GRANTED_CONSENT_PATH} must be a regular file`);
  if (Number(git(['cat-file', '-s', match[2]], checkout)) > GRANTED_CONSENT_MAX_BYTES) {
    return consentInvalid(`${GRANTED_CONSENT_PATH} is larger than ${GRANTED_CONSENT_MAX_BYTES} bytes`);
  }
  return parseGrantedConsent(git(['show', `${commit}:${GRANTED_CONSENT_PATH}`], checkout), { namespace });
}

const isInfrastructure = (error) => error instanceof InfrastructureError
  || (error && typeof error === 'object' && 'status' in error && 'stderr' in error)
  || GIT_COMMIT_FAILURE.test(error?.message ?? '');

const unavailable = (reason) => ({ status: 'unavailable', reason, leftOut: null, nodes: [], records: [] });

function invalid(log, message) {
  log(`graph-invalid: ${message}`);
  return { status: 'invalid', reason: 'graph-invalid', leftOut: null, nodes: [], records: [] };
}

function readGraph(checkout, commit, log) {
  let config;
  try {
    const raw = readAtCommit(checkout, commit, 'ontology.config.json');
    config = raw === null ? {} : JSON.parse(raw);
  } catch (error) {
    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
    return { failure: invalid(log, `ontology.config.json: ${error.message}`) };
  }
  try {
    const graph = loadSourceGraph({ checkout, commit, config, allowUncoveredEvidence: true });
    if (graph.status === 'unavailable') {
      return { failure: unavailable(graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent') };
    }
    return { graph };
  } catch (error) {
    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
    return { failure: invalid(log, error.message) };
  }
}

function coveredEvidence(graph, evidenceIris) {
  return evidenceIris
    .map((iri) => graph.evidence.get(iri))
    .filter((entry) => coverageFor(graph, entry.path).status === 'covered')
    .map(({ path, startLine, endLine, blobId, role }) => ({ path, startLine, endLine, blobId, lineCount: graph.lineCounts.get(path), role }));
}

/**
 * Projects one source's usage from its source graph, inside the open checkout (ADR 0062).
 * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string, warnings?: string[]}, log?: (line: string) => void,
 *   usageKinds?: string[]}} input The verified checkout, the commit the catalog reads, the source's consent, a build log
 *   writer, and the division's usage kinds (the five defaults unless division.json lists others, B27). The consent's
 *   warnings go to the build log first (B25).
 * @returns {{status: string, reason: string|null, leftOut: object|null, nodes: object[], records: object[]}} The Usage.
 * @throws {InfrastructureError} When git or the file system fails, so the build stops instead of publishing a wrong status.
 */
export function projectSourceUsage({ checkout, commit, consent, log = () => {}, usageKinds = USAGE_KINDS }) {
  for (const warning of consent.warnings ?? []) log(warning);
  if (!consent.ok) return notPublished(consent.reason);
  const { graph, failure } = readGraph(checkout, commit, log);
  if (failure) return failure;
  const kinds = new Set(usageKinds);
  const leftOut = { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 };
  const records = [];
  const named = new Set();
  for (const assertion of graph.assertions.values()) {
    if (assertion.basis !== 'direct') { leftOut.inferred++; continue; }
    const ends = [graph.nodes.get(assertion.subject).kind, graph.nodes.get(assertion.object).kind];
    if (!ends.some((kind) => kinds.has(kind))) { leftOut.noUsageKind++; continue; }
    const evidence = coveredEvidence(graph, assertion.evidenceIris);
    if (!evidence.length) { leftOut.noCoveredEvidence++; continue; }
    records.push({ type: 'assertion', id: assertion.iri, subject: assertion.subject, relationship: assertion.relationship, object: assertion.object, basis: 'direct', evidence });
    named.add(assertion.subject).add(assertion.object);
  }
  for (const node of graph.nodes.values()) {
    if (node.kind !== DECISION) continue;
    const evidence = coveredEvidence(graph, node.evidenceIris ?? []);
    if (!evidence.length) continue;
    records.push({ type: 'decision', id: node.iri, evidence });
    named.add(node.iri);
  }
  const uncovered = [...graph.evidence.values()].filter((entry) => coverageFor(graph, entry.path).status !== 'covered').length;
  if (uncovered) log(`coverage: dropped ${uncovered} evidence ${uncovered === 1 ? 'entry' : 'entries'} outside covered areas`);
  const nodes = [...named].map((iri) => {
    const node = graph.nodes.get(iri);
    return { iri, label: node.label, kind: node.kind, denotes: node.denotes ?? null, designStatus: node.designStatus ?? null };
  });
  return { status: 'available', reason: null, leftOut, nodes, records };
}

/**
 * Reads the committed projection's source entries, the build input for stale carry (ADR 0062, rule 6).
 * @param {string} root The division repository root.
 * @returns {Map<string, object>} Source entries by id; empty when the file is missing, unreadable or another version.
 */
export function readPublishedUsage(root) {
  const path = join(root, 'dist', USAGE_FILE);
  if (!existsSync(path)) return new Map();
  try {
    const value = JSON.parse(readFileSync(path, 'utf8'));
    if (value?.schemaVersion !== USAGE_SCHEMA_VERSION || !Array.isArray(value.sources)) return new Map();
    return new Map(value.sources.map((source) => [source.id, source]));
  } catch { return new Map(); }
}

/**
 * The usage of a granted source the catalog carries as stale.
 * @param {Map<string, object>} previous The committed projection's entries, from readPublishedUsage.
 * @param {string} id The source id.
 * @param {string} commit The carried commit.
 * @returns {object} The previous Usage unchanged when its commit matches, otherwise unavailable with source-not-readable.
 */
export function carryStaleUsage(previous, id, commit) {
  const entry = previous.get(id);
  if (!entry || entry.commit !== commit) return unavailable('source-not-readable');
  return { status: entry.status, reason: entry.reason, leftOut: entry.leftOut, nodes: entry.nodes, records: entry.records };
}
