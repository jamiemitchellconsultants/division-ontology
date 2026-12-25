// Collects one source's knowledge graph and cited lines from its open checkout (feature #478, ADR 0066).
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { citedStatements, labelBlankNodes } from './collected-graph-format.mjs';
import { coverageFor, loadSourceGraph, pinnedReader } from './c4/graph.mjs';
import { readAtCommit } from './c4/git.mjs';
import { InfrastructureError } from './errors.mjs';
import { safeDetail } from './import-status.mjs';
import { DECLARATION_PATH } from './relationships.mjs';

const BINDINGS_PATH = 'c4/bindings.json';
const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;
const isInfrastructure = (error) => error instanceof InfrastructureError
  || (error && typeof error === 'object' && 'status' in error && 'stderr' in error)
  || GIT_COMMIT_FAILURE.test(error?.message ?? '');

// A git or file system failure stops the build; anything else is a problem with the source's content.
function content(read, failed) {
  try { return read(); } catch (error) {
    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
    return failed(error);
  }
}

const linesOf = (text, startLine, endLine) => text.split('\n').slice(startLine - 1, endLine).join('\n');

/** An exported page's front matter with every line but its title and address left empty, or null for any other file. */
export function pageHeader(path, text) {
  if (!/\.(?:md|markdown)$/i.test(path)) return null;
  const lines = text.split('\n');
  const isDelimiter = (line) => line === '---' || line === '---\r';
  if (!isDelimiter(lines[0])) return null;
  const close = lines.findIndex((line, index) => index > 0 && isDelimiter(line));
  if (close < 0) return null;
  return lines.slice(0, close + 1).map((line, index) => (index === 0 || index === close || /^(?:title|confluence_url):/.test(line) ? line : '')).join('\n');
}

/** The identity evidence of every C4 binding in the division's working tree, or none when the file cannot be read. */
export function readBindingEvidence(root, log = () => {}) {
  const path = join(root, BINDINGS_PATH);
  if (!existsSync(path)) return [];
  try { return JSON.parse(readFileSync(path, 'utf8')).bindings.map((binding) => binding.identityEvidence); }
  catch (error) { log(`${BINDINGS_PATH}: no binding lines collected: ${error.message}`); return []; }
}

function bindingLines(id, bindingEvidence, read, log) {
  const found = new Map();
  for (const evidence of bindingEvidence) {
    if (evidence?.sourceId !== id) continue;
    const { path, startLine, endLine, blobId } = evidence;
    const file = content(() => read(path), () => null);
    const whole = Number.isSafeInteger(startLine) && Number.isSafeInteger(endLine) && startLine >= 1 && endLine >= startLine;
    if (!file || file.text === null || !whole || file.blobId !== blobId || endLine > file.lineCount) {
      log(`${BINDINGS_PATH}: ${path} lines ${startLine}-${endLine} do not match this commit; the binding will be reported as stale`);
      continue;
    }
    found.set(JSON.stringify([path, startLine, endLine]), { path, startLine, endLine, blobId, citedText: linesOf(file.text, startLine, endLine) });
  }
  return [...found.values()];
}

/**
 * Collects a source's graph at the commit its ontology is read from.
 * @param {{id: string, origin: 'registered'|'granted', namespace?: string, checkout: string, commit: string, bindingEvidence?: object[], log?: (line: string) => void}} input
 * @returns {{state: {status: string, reason: {code: string, detail: string}|null}, graph: object|null, statements: object[], cited: object[]}}
 *   The CollectedGraphStatus, the verified graph for the usage projector, and the statements of the two named graphs.
 * @throws {InfrastructureError} When git or the file system fails.
 */
export function collectSourceGraph({ id, origin, namespace, checkout, commit, bindingEvidence = [], log = () => {} }) {
  const read = pinnedReader(checkout, commit);
  const outcome = content(() => {
    const raw = readAtCommit(checkout, commit, 'ontology.config.json');
    let config;
    try { config = raw === null ? {} : JSON.parse(raw); } catch (error) { throw new Error(`ontology.config.json: ${error.message}`); }
    const graph = loadSourceGraph({ checkout, commit, config, read, baseIRI: namespace });
    if (graph.status === 'available') return { state: { status: 'available', reason: null }, graph, config };
    const code = graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent';
    return { state: { status: 'unavailable', reason: { code, detail: '' } } };
  }, (error) => {
    log(`graph-invalid: ${error.message}`);
    return { state: { status: 'invalid', reason: { code: 'graph-invalid', detail: safeDetail(error.message) } } };
  });
  const { state, graph = null, config } = outcome;
  const cited = { evidenceSelectors: null, relationshipNames: null, files: new Map(), evidence: new Map(), bindings: bindingLines(id, bindingEvidence, read, log) };
  if (graph) {
    cited.evidenceSelectors = config.sourceGraph.evidence ?? null;
    // An unreadable declaration is kept as text that is not a declaration, so a snapshot reports it as invalid.
    if (origin === 'granted') cited.relationshipNames = content(() => readAtCommit(checkout, commit, DECLARATION_PATH), () => '');
    for (const { iri, path, startLine, endLine } of graph.evidence.values()) {
      cited.evidence.set(iri, { citedText: linesOf(read(path).text, startLine, endLine), coverageStatus: coverageFor(graph, path).status });
    }
  }
  for (const path of new Set([...(graph?.evidence.values() ?? []), ...cited.bindings].map((entry) => entry.path))) {
    const { text, blobId, lineCount } = read(path);
    cited.files.set(path, { blobId, lineCount, pageHeader: pageHeader(path, text) });
  }
  const statements = graph ? graph.files.flatMap(({ file, quads }) => labelBlankNodes(quads, id, file)) : [];
  return { state, graph, statements, cited: citedStatements(id, cited) };
}
