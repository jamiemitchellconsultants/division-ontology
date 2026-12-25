// The named graphs and terms of dist/graphs.nq (feature #478, ADR 0065). No other module knows them.
import { createHash } from 'node:crypto';
import { DataFactory, Parser, Store } from 'n3';
import { nquads } from './output.mjs';

const { blankNode, literal, namedNode, quad } = DataFactory;
const XSD_INTEGER = namedNode('http://www.w3.org/2001/XMLSchema#integer');

/** The generated file, under dist/. */
export const GRAPHS_FILE = 'graphs.nq';
/** The namespace of the terms the division adds. */
export const TERM = 'urn:division-ontology:term:';

/** Why a source has no collected graph, by status (ADR 0066). */
export const GRAPH_REASONS = Object.freeze({
  unavailable: Object.freeze(['graph-not-enabled', 'graph-absent', 'graph-not-collected']),
  invalid: Object.freeze(['graph-invalid']),
});

/** The CollectedGraphStatus of a source last published before graphs were collected. */
export const NOT_COLLECTED = Object.freeze({ status: 'unavailable', reason: Object.freeze({ code: 'graph-not-collected', detail: 'last published before graphs were collected' }) });

const term = (name) => namedNode(TERM + name);
const sha256 = (text) => createHash('sha256').update(text).digest('hex');
const integer = (value) => literal(String(value), XSD_INTEGER);

/** The named graphs of one source at one commit. */
export function graphNames(id, commit) {
  const key = `${encodeURIComponent(id)}:${commit}`;
  return { statements: `urn:division-ontology:source-graph:${key}`, cited: `urn:division-ontology:cited:${key}` };
}

/** Gives a graph file's blank nodes labels made from the source, the file and their order in it. */
export function labelBlankNodes(quads, id, file) {
  const prefix = `g${sha256(`${id}\0${file}`).slice(0, 16)}n`;
  const labels = new Map();
  const relabel = (item) => {
    if (item.termType !== 'BlankNode') return item;
    if (!labels.has(item.value)) labels.set(item.value, blankNode(prefix + labels.size));
    return labels.get(item.value);
  };
  return quads.map((item) => quad(relabel(item.subject), item.predicate, relabel(item.object)));
}

/** The statements the division adds for one source. */
export function citedStatements(id, cited) {
  const out = [];
  const add = (subject, name, object) => out.push(quad(subject, term(name), object));
  const source = namedNode(`urn:division-ontology:source:${encodeURIComponent(id)}`);
  if (cited.evidenceSelectors) add(source, 'evidenceSelectors', literal(JSON.stringify(cited.evidenceSelectors)));
  if (cited.relationshipNames !== null) add(source, 'relationshipNames', literal(cited.relationshipNames));
  for (const [path, file] of cited.files) {
    const subject = namedNode(`urn:division-ontology:cited-file:${encodeURIComponent(id)}:${encodeURIComponent(path)}`);
    add(subject, 'path', literal(path));
    add(subject, 'blobId', literal(file.blobId));
    add(subject, 'lineCount', integer(file.lineCount));
    if (file.pageHeader !== null) add(subject, 'pageHeader', literal(file.pageHeader));
  }
  for (const [iri, entry] of cited.evidence) {
    add(namedNode(iri), 'citedText', literal(entry.citedText));
    add(namedNode(iri), 'coverageStatus', literal(entry.coverageStatus));
  }
  for (const entry of cited.bindings) {
    const { path, startLine, endLine, blobId } = entry;
    const subject = namedNode(`urn:division-ontology:binding-evidence:${encodeURIComponent(id)}:${sha256(JSON.stringify([path, startLine, endLine, blobId])).slice(0, 16)}`);
    add(subject, 'path', literal(path));
    add(subject, 'startLine', integer(startLine));
    add(subject, 'endLine', integer(endLine));
    add(subject, 'blobId', literal(blobId));
    add(subject, 'citedText', literal(entry.citedText));
  }
  return out;
}

/** Writes dist/graphs.nq. Each entry is {id, commit, statements, cited}, with quads in the default graph. */
export async function renderGraphs(entries) {
  const all = [];
  for (const { id, commit, statements, cited } of entries) {
    const names = graphNames(id, commit);
    for (const [items, name] of [[statements, names.statements], [cited, names.cited]]) {
      const graph = namedNode(name);
      for (const item of items) all.push(quad(item.subject, item.predicate, item.object, graph));
    }
  }
  // A store drops a statement that two of a source's files repeat.
  return all.length ? nquads(new Store(all).getQuads()) : '';
}

/** Parses dist/graphs.nq into its named graphs, keeping blank node labels. */
export function parseGraphs(text) {
  const graphs = new Map();
  let quads;
  try { quads = new Parser({ format: 'N-Quads', blankNodePrefix: '' }).parse(text); }
  catch (error) { throw new Error(`dist/${GRAPHS_FILE} cannot be read: ${error.message}; restore dist/ from the last good commit, then build again`, { cause: error }); }
  for (const item of quads) {
    if (!graphs.has(item.graph.value)) graphs.set(item.graph.value, []);
    graphs.get(item.graph.value).push(quad(item.subject, item.predicate, item.object));
  }
  return graphs;
}

/** One source's collected statements, or null when the file holds neither of its named graphs. */
export function collectedStatements(graphs, id, commit) {
  const names = graphNames(id, commit);
  const statements = graphs.get(names.statements), cited = graphs.get(names.cited);
  return statements || cited ? { statements: statements ?? [], cited: cited ?? [] } : null;
}

/** Reads the division's own statements back into the shape citedStatements takes. */
export function readCited(quads) {
  const subjects = new Map();
  for (const item of quads) {
    if (!subjects.has(item.subject.value)) subjects.set(item.subject.value, {});
    subjects.get(item.subject.value)[item.predicate.value.slice(TERM.length)] = item.object.value;
  }
  const cited = { evidenceSelectors: null, relationshipNames: null, files: new Map(), evidence: new Map(), bindings: [] };
  for (const [subject, values] of subjects) {
    if (subject.startsWith('urn:division-ontology:cited-file:')) {
      cited.files.set(values.path, { blobId: values.blobId, lineCount: Number(values.lineCount), pageHeader: values.pageHeader ?? null });
    } else if (subject.startsWith('urn:division-ontology:binding-evidence:')) {
      cited.bindings.push({ path: values.path, startLine: Number(values.startLine), endLine: Number(values.endLine), blobId: values.blobId, citedText: values.citedText });
    } else if (subject.startsWith('urn:division-ontology:source:')) {
      if (values.evidenceSelectors !== undefined) cited.evidenceSelectors = JSON.parse(values.evidenceSelectors);
      cited.relationshipNames = values.relationshipNames ?? null;
    } else cited.evidence.set(subject, { citedText: values.citedText, coverageStatus: values.coverageStatus });
  }
  return cited;
}
