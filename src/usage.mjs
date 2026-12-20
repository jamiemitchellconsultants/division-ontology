// Usage projection for one source (feature #441, ADRs 0061 and 0062).
import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
import { readAtCommit } from './c4/git.mjs';
import { InfrastructureError } from './errors.mjs';
import { KIT, USAGE_KINDS, notPublished } from './usage-format.mjs';

const DECISION = KIT + 'decision';
const usageKinds = new Set(USAGE_KINDS);
const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;

/**
 * A registered source's consent: only the JSON value true in its sources.json entry gives it.
 * @param {object} source The raw sources.json entry.
 * @returns {{ok: true} | {ok: false, reason: 'consent-absent'}} The consent.
 */
export function registeredConsent(source) {
  return source?.publishUsage === true ? { ok: true } : { ok: false, reason: 'consent-absent' };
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
    const graph = loadSourceGraph({ checkout, commit, config });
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
 * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string}, log?: (line: string) => void}} input
 *   The verified checkout, the commit the catalog reads, the source's consent and a build log writer.
 * @returns {{status: string, reason: string|null, leftOut: object|null, nodes: object[], records: object[]}} The Usage.
 * @throws {InfrastructureError} When git or the file system fails, so the build stops instead of publishing a wrong status.
 */
export function projectSourceUsage({ checkout, commit, consent, log = () => {} }) {
  if (!consent.ok) return notPublished(consent.reason);
  const { graph, failure } = readGraph(checkout, commit, log);
  if (failure) return failure;
  const leftOut = { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 };
  const records = [];
  const named = new Set();
  for (const assertion of graph.assertions.values()) {
    if (assertion.basis !== 'direct') { leftOut.inferred++; continue; }
    const kinds = [graph.nodes.get(assertion.subject).kind, graph.nodes.get(assertion.object).kind];
    if (!kinds.some((kind) => usageKinds.has(kind))) { leftOut.noUsageKind++; continue; }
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
  const nodes = [...named].map((iri) => {
    const node = graph.nodes.get(iri);
    return { iri, label: node.label, kind: node.kind, denotes: node.denotes ?? null, designStatus: node.designStatus ?? null };
  });
  return { status: 'available', reason: null, leftOut, nodes, records };
}
