// Writes Ontology Kit schema 2 source graphs, with their evidence files, for usage projection tests (feature #441).
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';

/** The Ontology Kit schema namespace. */
export const KIT = 'https://ontology-kit.dev/schema#';
/** The namespace of the fixture graph's own IRIs. */
export const G = 'https://example.test/booking/graph#';
/** Text that appears only in graph comments and evidence files, never in a projection (Q3). */
export const SECRET_DEFINITION = 'Q3-DEFINITION-the-orders-api-takes-payment';
/** Text that appears only inside evidence files, never in a projection (Q3). */
export const SECRET_CONTENT = 'Q3-FILE-CONTENT-const-secretRate';

/**
 * The git blob id of a file's bytes.
 * @param {string} text The file content, written as UTF-8.
 * @returns {string} The 40-character SHA-1 blob id.
 */
export function blobId(text) {
  const bytes = Buffer.from(text, 'utf8');
  return createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');
}

/**
 * The Ontology Kit line count: LF bytes, plus one when the file is non-empty and does not end in LF.
 * @param {string} text The file content.
 * @returns {number} The line count.
 */
export function kitLineCount(text) {
  const newlines = text.split('\n').length - 1;
  return newlines + (text.length > 0 && !text.endsWith('\n') ? 1 : 0);
}

const FILES = {
  'src/orders-api.ts': `export const api = 'orders';\n// ${SECRET_CONTENT}\nexport const db = 'pg';\nexport function start() {}\n`,
  'src/symbols.ts': 'export function placeOrder() { return charge(); }\nexport function charge() {}\n',
  'src/no-final-newline.ts': 'export const one = 1;\nexport const two = 2;',
  'docs/adr/0001-use-postgresql.md': '# Use PostgreSQL\n\nAccepted.\n',
  'docs/adr/0002-try-a-queue.md': '# Try a queue\n\nProposed.\n',
  'vendor/lib.ts': 'export const vendored = true;\n',
};

const config = {
  sourceGraph: {
    enabled: true,
    root: 'graph',
    evidence: { implementation: ['src/**', 'vendor/**'], 'selected-document': ['docs/adr/**'] },
  },
};

const evidence = (name, path, startLine, endLine, role) => [
  `:${name} a kit:GraphEvidence ; kit:path ${JSON.stringify(path)} ; kit:startLine ${startLine} ; kit:endLine ${endLine} ;`,
  `  kit:blobId "${blobId(FILES[path])}" ; kit:role kit:role-${role} .`,
].join('\n');
const node = (name, kind, label, extra = '') => `:${name} a kit:GraphNode ; kit:kind kit:${kind} ; rdfs:label ${JSON.stringify(label)} ; rdfs:comment "${SECRET_DEFINITION}"${extra} .`;
const assertion = (name, subject, relationship, object, basis, evidenceNames) =>
  `:${name} a kit:GraphAssertion ; kit:subject :${subject} ; kit:relationship ${relationship} ; kit:object :${object} ; kit:basis kit:${basis} ; kit:evidence ${evidenceNames.map((e) => ':' + e).join(', ')} .`;

/**
 * The files of a source whose schema 2 graph covers every usage behaviour in one place.
 * Included: a-depends (B2), a-implements (B3), a-own-relationship (B4, two evidence entries), decisions adr-1 and adr-2 (B10).
 * Left out: a-depends-inferred and a-only-inferred (inferred), a-calls (no usage kind).
 * @param {{conceptIri?: string, uncoveredEvidence?: boolean}} [options] conceptIri is what orders-api denotes;
 *   uncoveredEvidence adds evidence in an excluded area: a third evidence entry on a-own-relationship, and a-vendored,
 *   whose only evidence is there. The usage projection drops that evidence (B7); C4 views refuse the graph.
 * @returns {Record<string, string>} Repository paths and their text, ready for commitSource.
 */
export function usageGraphFiles({ conceptIri = 'https://example.test/example-booking#Thing', uncoveredEvidence = false } = {}) {
  const turtle = [
    `@prefix : <${G}> . @prefix kit: <${KIT}> . @prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .`,
    ':manifest a kit:SourceKnowledgeGraph ; kit:schemaVersion 2 .',
    ':covered a kit:GraphCoverage ; kit:pathSelector "**" ; kit:priority 0 ; kit:status kit:covered .',
    ':vendored a kit:GraphCoverage ; kit:pathSelector "vendor/**" ; kit:priority 1 ; kit:status kit:excluded ; kit:reason "third-party code" .',
    evidence('e-api', 'src/orders-api.ts', 1, 2, 'implementation'),
    evidence('e-api-db', 'src/orders-api.ts', 3, 3, 'implementation'),
    evidence('e-symbols', 'src/symbols.ts', 1, 1, 'implementation'),
    evidence('e-last-line', 'src/no-final-newline.ts', 2, 2, 'implementation'),
    evidence('e-adr-1', 'docs/adr/0001-use-postgresql.md', 1, 3, 'selected-document'),
    evidence('e-adr-2', 'docs/adr/0002-try-a-queue.md', 1, 3, 'selected-document'),
    ...(uncoveredEvidence ? [evidence('e-vendor', 'vendor/lib.ts', 1, 1, 'implementation')] : []),
    node('orders-api', 'component', 'orders-api', ` ; kit:denotes <${conceptIri}>`),
    node('pg', 'dependency', 'pg'),
    node('orders-file', 'source-file', 'orders.ts'),
    node('place-order', 'source-symbol', 'placeOrder'),
    node('charge', 'source-symbol', 'charge'),
    node('adr-1', 'decision', 'Use PostgreSQL', ' ; kit:designStatus kit:accepted ; kit:evidence :e-adr-1'),
    node('adr-2', 'decision', 'Try a queue', ' ; kit:designStatus kit:proposed ; kit:evidence :e-adr-2'),
    assertion('a-depends', 'orders-api', 'kit:depends-on', 'pg', 'direct', ['e-api']),
    assertion('a-depends-inferred', 'orders-api', 'kit:depends-on', 'pg', 'inferred', ['e-api']),
    assertion('a-only-inferred', 'pg', 'kit:supports', 'orders-api', 'inferred', ['e-api']),
    assertion('a-implements', 'orders-file', 'kit:implements', 'orders-api', 'direct', ['e-last-line']),
    assertion('a-calls', 'place-order', 'kit:calls', 'charge', 'direct', ['e-symbols']),
    assertion('a-own-relationship', 'orders-api', '<https://example.test/booking/relationships#reads-from>', 'pg', 'direct',
      uncoveredEvidence ? ['e-api-db', 'e-api', 'e-vendor'] : ['e-api-db', 'e-api']),
    ...(uncoveredEvidence ? [assertion('a-vendored', 'orders-api', 'kit:depends-on', 'pg', 'direct', ['e-vendor'])] : []),
    '',
  ].join('\n');
  return { ...FILES, 'ontology.config.json': `${JSON.stringify(config, null, 2)}\n`, 'graph/graph.ttl': turtle };
}

const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();

/**
 * Creates a throwaway git repository holding the given files in one commit.
 * @param {Record<string, string>} files Repository paths and their text.
 * @returns {{dir: string, commit: string, cleanup: () => void}} The checkout, its commit and a remover.
 */
export function createGraphSource(files) {
  const dir = mkdtempSync(join(tmpdir(), 'usage-source-'));
  git(dir, 'init', '-q', '-b', 'main');
  for (const [path, text] of Object.entries(files)) {
    mkdirSync(dirname(join(dir, path)), { recursive: true });
    writeFileSync(join(dir, path), text);
  }
  git(dir, 'add', '-A');
  git(dir, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '--allow-empty', '-m', 'graph');
  return { dir, commit: git(dir, 'rev-parse', 'HEAD'), cleanup: () => rmSync(dir, { recursive: true, force: true }) };
}

/**
 * The files of a reference-size source graph for Q1: by default 10,000 nodes and 50,000 direct assertions,
 * every assertion naming a component, cited by evidence spread over 100 files.
 * @param {{nodes?: number, assertions?: number, files?: number}} [size] The graph size.
 * @returns {Record<string, string>} Repository paths and their text, ready for createGraphSource.
 */
export function largeUsageGraphFiles({ nodes = 10000, assertions = 50000, files = 100 } = {}) {
  const out = {};
  const lines = [`@prefix : <${G}> . @prefix kit: <${KIT}> . @prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .`,
    ':manifest a kit:SourceKnowledgeGraph ; kit:schemaVersion 2 .',
    ':covered a kit:GraphCoverage ; kit:pathSelector "**" ; kit:priority 0 ; kit:status kit:covered .'];
  for (let f = 0; f < files; f++) {
    const path = `src/file-${f}.ts`;
    out[path] = Array.from({ length: 20 }, (_, i) => `export const line${i} = ${f};`).join('\n') + '\n';
    for (let e = 0; e < 10; e++) {
      lines.push(`:e-${f}-${e} a kit:GraphEvidence ; kit:path "${path}" ; kit:startLine ${e + 1} ; kit:endLine ${e + 2} ; kit:blobId "${blobId(out[path])}" ; kit:role kit:role-implementation .`);
    }
  }
  for (let i = 0; i < nodes; i++) lines.push(`:n-${i} a kit:GraphNode ; kit:kind kit:${i % 2 ? 'source-file' : 'component'} ; rdfs:label "node ${i}" .`);
  for (let i = 0; i < assertions; i++) {
    const subject = (i * 2) % nodes, object = (i * 7 + 1) % nodes;
    lines.push(`:a-${i} a kit:GraphAssertion ; kit:subject :n-${subject} ; kit:relationship kit:depends-on ; kit:object :n-${object} ; kit:basis kit:direct ; kit:evidence :e-${i % files}-${i % 10} .`);
  }
  out['ontology.config.json'] = JSON.stringify({ sourceGraph: { enabled: true, root: 'graph', evidence: { implementation: ['src/**'] } } });
  out['graph/graph.ttl'] = `${lines.join('\n')}\n`;
  return out;
}
