import { execFileSync } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { parseArgs } from 'node:util';
import { pathToFileURL } from 'node:url';
import { DataFactory, Writer } from 'n3';
import { runCli } from '../../../src/cli.mjs';
import { buildBundle, writeBundle } from '../../../src/workspace/bundle.mjs';
import { pinGitEnvironment } from '../../../test/fixtures/deterministic-git.mjs';

const { namedNode, literal, quad } = DataFactory;
const K = 'https://ontology-kit.dev/schema#', RDF = 'http://www.w3.org/1999/02/22-rdf-syntax-ns#';
const RDFS = 'http://www.w3.org/2000/01/rdf-schema#';
export const landscape = { sourceId: 'fixture/synthetic-landscape', base: 'https://example.test/landscape/graph#',
  treeNodes: 2001, fanOut: 4, hubs: 3, hubLeaves: 150, islandNodes: 50 };

function random(seed) {
  let state = seed >>> 0;
  return () => {
    state = (state + 0x6D2B79F5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export function landscapeShape(seed) {
  const next = random(seed);
  const labels = Array.from({ length: landscape.treeNodes }, (_, i) => i).sort(() => next() - 0.5);
  const firstLeaf = Math.ceil((landscape.treeNodes - 1) / landscape.fanOut);
  const leaves = Array.from({ length: landscape.treeNodes - firstLeaf }, (_, i) => firstLeaf + i);
  const hubs = [];
  while (hubs.length < landscape.hubs) {
    const pick = leaves[Math.floor(next() * leaves.length)];
    if (!hubs.includes(pick)) hubs.push(pick);
  }
  return { labels, hubs: hubs.sort((a, b) => a - b) };
}

const nid = i => i === 0 ? 'Start' : `n${i}`;
const git = (root, ...args) => execFileSync('git', args, { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const put = (root, file, data) => {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, data);
};
const init = (root, origin) => {
  mkdirSync(root, { recursive: true });
  git(root, 'init', '-q', '-b', 'main');
  git(root, 'remote', 'add', 'origin', origin);
};
const commit = root => {
  git(root, 'add', '.');
  git(root, 'commit', '-qm', 'Create synthetic landscape fixture');
  return git(root, 'rev-parse', 'HEAD');
};

function graphTurtle(shape, blob, path) {
  const { base } = landscape;
  const w = new Writer({ prefixes: { k: K, rdf: RDF, rdfs: RDFS, g: base } });
  const add = (s, p, o) => w.addQuad(quad(namedNode(base + s), namedNode(p), o));
  const iri = x => namedNode(K + x);
  const lit = x => literal(String(x));
  const type = (s, t) => add(s, RDF + 'type', iri(t));
  type('graph', 'SourceKnowledgeGraph');
  add('graph', K + 'schemaVersion', lit(1));
  const nodes = [];
  const edges = [];
  const label = text => text;
  for (let i = 0; i < landscape.treeNodes; i++) nodes.push([nid(i), i === 0 ? 'Start' : `Service ${shape.labels[i]}`]);
  for (let i = 1; i < landscape.treeNodes; i++) edges.push([nid(Math.floor((i - 1) / landscape.fanOut)), nid(i)]);
  shape.hubs.forEach((hub, h) => {
    for (let l = 0; l < landscape.hubLeaves; l++) {
      nodes.push([`h${h}l${l}`, `Spoke ${h}-${l}`]);
      edges.push([nid(hub), `h${h}l${l}`]);
    }
  });
  for (let i = 0; i < landscape.islandNodes; i++) {
    nodes.push([`i${i}`, `Island ${i}`]);
    if (i > 0) edges.push([`i${i - 1}`, `i${i}`]);
  }
  for (const [name, text] of nodes) {
    type(name, 'GraphNode');
    add(name, K + 'kind', iri('component'));
    add(name, RDFS + 'label', lit(label(text)));
  }
  type('evidence', 'GraphEvidence');
  for (const [key, value] of Object.entries({ path, startLine: 1, endLine: 5, blobId: blob })) add('evidence', K + key, lit(value));
  add('evidence', K + 'role', iri('implementation'));
  edges.forEach(([from, to], index) => {
    const name = `edge${index}`;
    type(name, 'GraphAssertion');
    add(name, K + 'subject', namedNode(base + from));
    add(name, K + 'object', namedNode(base + to));
    add(name, K + 'relationship', iri('contains'));
    add(name, K + 'basis', iri('direct'));
    add(name, K + 'evidence', namedNode(base + 'evidence'));
  });
  for (const [name, selector, status, reason] of [['docs', 'docs/**', 'covered', null],
    ['code', 'src/**', 'unknown', 'No application code is included in this synthetic fixture.'],
    ['private', 'private/**', 'excluded', 'Private integration details are deliberately omitted.']]) {
    type(name, 'GraphCoverage');
    add(name, K + 'pathSelector', lit(selector));
    add(name, K + 'priority', lit(1));
    add(name, K + 'status', iri(status));
    if (reason) add(name, K + 'reason', lit(reason));
  }
  let turtle;
  w.end((error, text) => { if (error) throw error; turtle = text; });
  return turtle;
}

export async function seedLargeGraphFixture(checkouts, bundleDirectory, seed = 17) {
  pinGitEnvironment();
  const root = resolve(checkouts);
  mkdirSync(root, { recursive: true });
  const id = landscape.sourceId;
  const url = `https://github.com/${id}.git`;
  const namespace = 'https://example.test/landscape/ontology#';
  const path = join(root, 'landscape');
  init(path, url);
  put(path, 'docs/ontology.ttl', `@prefix : <${namespace}> .\n@prefix owl: <http://www.w3.org/2002/07/owl#> .\n@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .\n:Landscape a owl:Class; rdfs:label "Landscape"; rdfs:comment "Synthetic landscape concept." .\n`);
  const evidencePath = 'docs/architecture.md';
  put(path, evidencePath, '# Synthetic landscape\n\nThis fabricated evidence supports every edge of a synthetic acceptance fixture.\n\nIt is generated.\n\nDo not rely on it.\n');
  const blob = git(path, 'hash-object', evidencePath);
  put(path, 'graph/manifest.ttl', graphTurtle(landscapeShape(seed), blob, evidencePath));
  put(path, 'ontology.config.json', JSON.stringify({ sourceGraph: { enabled: true, root: 'graph', evidence: { implementation: ['docs/**'] } } }, null, 2) + '\n');
  commit(path);
  const divisionRoot = join(root, 'division');
  init(divisionRoot, 'https://github.com/fixture/division.git');
  put(divisionRoot, 'core/ontology.ttl', '@prefix : <https://github.com/jamiemitchellconsultants/division-ontology#> .\n@prefix owl: <http://www.w3.org/2002/07/owl#> .\n@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .\n:BusinessOrder a owl:Class; rdfs:label "BusinessOrder"; rdfs:comment "A request for goods made by a customer." .\n');
  put(divisionRoot, 'division.json', JSON.stringify({ namespace: 'https://github.com/jamiemitchellconsultants/division-ontology#', stewards: ['steward-one'] }, null, 2) + '\n');
  put(divisionRoot, 'sources.json', JSON.stringify({ sources: [{ id, url, ref: 'main', ontologyPath: 'docs/ontology.ttl', namespace }] }, null, 2) + '\n');
  put(divisionRoot, 'c4/mappings.json', JSON.stringify({ schemaVersion: 1, mappings: [] }, null, 2) + '\n');
  put(divisionRoot, 'c4/bindings.json', JSON.stringify({ schemaVersion: 1, bindings: [] }, null, 2) + '\n');
  await runCli(['build', '--checkout', `${id}=${path}`], { root: divisionRoot });
  const revision = commit(divisionRoot);
  const bundle = buildBundle({ divisionRoot, catalogCommit: revision, registryCommit: revision, checkouts: new Map([[id, path]]) });
  writeBundle(bundle, resolve(bundleDirectory));
  put(root, 'fixture.json', JSON.stringify({ divisionRoot, commit: revision, checkouts: { [id]: path }, seed }, null, 2) + '\n');
  return bundle.id;
}

// pathToFileURL so the check also matches a Windows path such as C:\...\seed-large-graph-fixture.mjs.
if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  const { values, positionals } = parseArgs({ allowPositionals: true, options: { seed: { type: 'string', default: '17' } } });
  const [checkouts, bundle] = positionals;
  if (!checkouts || !bundle) throw new Error('Usage: seed-large-graph-fixture.mjs <checkouts> <bundle> [--seed N]');
  process.stdout.write(await seedLargeGraphFixture(checkouts, bundle, Number(values.seed)) + '\n');
}
