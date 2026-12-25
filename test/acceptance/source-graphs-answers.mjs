// The expected answers and source readings that the local and deployed acceptance of feature #478 share.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { Parser } from 'n3';
import oxigraph from 'oxigraph';

export const KIT = 'https://ontology-kit.dev/schema#';
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'] });
export const lines = (text, from, to) => text.split('\n').slice(from - 1, to).join('\n');
export const queriesIn = (guide) => [...guide.matchAll(/```sparql\n([\s\S]*?)```/g)].map((match) => match[1]);

/** Loads a clone's published data into a standard SPARQL engine and runs one query. */
export function ask(root, query, files = ['combined.nq', 'graphs.nq']) {
  const store = new oxigraph.Store();
  for (const name of files) store.load(readFileSync(join(root, 'dist', name), 'utf8'), { format: 'application/n-quads' });
  return store.query(query).map((row) => Object.fromEntries([...row].map(([name, term]) => [name, term.value])));
}

// Test repositories may carry a prefix, so a source is known by the last part of its name.
const sourceOf = (graph) => decodeURIComponent(graph.split(':')[3]).split(/[/-]/).at(-1);
const table = (rows, ...names) => rows.map((row) => names.map((name) => (name === 'graph' ? sourceOf(row.graph) : row[name]))).sort();

/** Reads one source with git and n3 alone: its commit, its graph statements and its citations. */
export function readOriginal(checkout) {
  const commit = git(checkout, 'rev-parse', 'HEAD').trim();
  const show = (path) => git(checkout, 'show', `${commit}:${path}`);
  const quads = git(checkout, 'ls-tree', '-r', '--name-only', commit, '--', 'graph').split('\n').filter((path) => path.endsWith('.ttl')).flatMap((path) => new Parser().parse(show(path)));
  const value = (subject, term) => quads.find((item) => item.subject.value === subject && item.predicate.value === KIT + term).object.value;
  const evidence = [...new Set(quads.filter((item) => item.object.value === `${KIT}GraphEvidence`).map((item) => item.subject.value))]
    .map((iri) => ({ iri, path: value(iri, 'path'), start: Number(value(iri, 'startLine')), end: Number(value(iri, 'endLine')), blob: value(iri, 'blobId') }));
  return { checkout, commit, show, quads, evidence };
}

/** Q1: every statement and every cited line of a source is in the division, exactly. Returns the two counts. */
export function checkNothingLost(root, id, { commit, quads, evidence, show }) {
  const published = new Parser({ format: 'N-Quads' }).parse(readFileSync(join(root, 'dist/graphs.nq'), 'utf8'));
  const key = (item) => JSON.stringify([item.subject.id, item.predicate.id, item.object.id]), suffix = `${encodeURIComponent(id)}:${commit}`;
  const collected = published.filter((item) => item.graph.value === `urn:division-ontology:source-graph:${suffix}`).map(key).sort();
  assert.deepEqual(collected, [...new Set(quads.map(key))].sort(), id);
  const texts = new Map(published.filter((item) => item.graph.value === `urn:division-ontology:cited:${suffix}` && item.predicate.value.endsWith(':citedText')).map((item) => [item.subject.value, item.object.value]));
  for (const item of evidence) assert.equal(texts.get(item.iri), lines(show(item.path), item.start, item.end), item.iri);
  return { statements: collected.length, citations: evidence.length };
}

/** B6: questions 1 to 4. */
export function checkOneSource([talksTo, decisions, inferred, areas]) {
  assert.deepEqual(table(talksTo, 'target'), [['Email and SMS provider'], ['Order event publisher'], ['Orders database'], ['Payment gateway']]);
  assert.ok(talksTo.every((row) => row.text.startsWith('- The Checkout service ')), 'each with its supporting text');
  assert.deepEqual(table(decisions, 'decision', 'target').map(([decision, target]) => `${decision.slice(0, 8)}: ${target}`), ['ADR 0001: Warehouse service', 'ADR 0002: Warehouse service', 'ADR 0003: Carrier integration adapter']);
  assert.deepEqual(table(inferred, 'graph', 'from', 'to'), [['accounting', 'Month-end close', 'Revenue recognition'], ['ecommerce', 'Refund handling', 'Accounting ledger'], ['ecommerce', 'Storefront API', 'Address lookup service'], ['warehouse', 'Returns receiving', 'Accounting']]);
  assert.ok(inferred.every((row) => row.text));
  assert.deepEqual(table(areas, 'graph', 'area').map((row) => row.join(' ')), ['accounting private/**', 'accounting src/accounting/legacy_vat/**', 'ecommerce private/**', 'ecommerce src/legacy/**', 'warehouse private/**', 'warehouse scripts/**']);
}

/** B7: questions 5 and 6. `originals` maps ecommerce and warehouse to what readOriginal returned. */
export function checkAcrossSources([, , , , denotes, claims], originals) {
  assert.deepEqual(table(denotes, 'graph', 'label'), [['ecommerce', 'Order processing'], ['warehouse', 'Order intake']]);
  // Every assertion that names one of those nodes, worked out from the sources themselves.
  const expected = [['ecommerce', 'component'], ['warehouse', 'order-intake']].flatMap(([name, node]) => {
    const iri = `https://example.test/${name}/graph#${node}`;
    return [...new Set(originals.get(name).quads.filter((item) => [`${KIT}subject`, `${KIT}object`].includes(item.predicate.value) && item.object.value === iri).map((item) => item.subject.value))].map((assertion) => [name, assertion]);
  }).sort();
  assert.deepEqual([...new Set(table(claims, 'graph', 'assertion').map((row) => JSON.stringify(row)))].map((row) => JSON.parse(row)), expected);
  assert.ok(claims.every((row) => row.text));
}
