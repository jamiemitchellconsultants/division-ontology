#!/usr/bin/env node
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { buildCatalog, loadLinks } from './catalog.mjs';
import { GRAPHS_FILE, renderGraphs } from './collected-graph-format.mjs';
import { collectSourceGraph, readBindingEvidence } from './collected-graphs.mjs';
import { parseTurtle, readSourceOntology } from './rdf.mjs';
import { loadRetired, loadSources, resolveSource } from './sources.mjs';
import { loadDivision } from './division.mjs';
import { checkOutputs, renderOutputs, writeOutputs } from './output.mjs';
import { classifyGrantedSources, readPublishedState } from './import-status.mjs';
import { discoverGrants, githubGrantProvider } from './grants.mjs';
import { importGrantedSources } from './granted-sources.mjs';
import { checkRelationships, formatProblem } from './relationships.mjs';
import { readAtCommit } from './c4/git.mjs';
import { USAGE_FILE, USAGE_KINDS, notPublished, renderUsage } from './usage-format.mjs';
import { carryStaleUsage, kindsOutsideKit, projectSourceUsage, readPublishedUsage, registeredConsent } from './usage.mjs';

const relationshipsUsage = 'usage: node src/cli.mjs relationships check [--base <ref>]';

// Feature #387: checks the relationship lists in the working tree, compared with a base ref when one is given (ADR 0055).
export function runRelationshipsCheck({ root, base = null }) {
  const readHead = (path) => (existsSync(join(root, path)) ? readFileSync(join(root, path), 'utf8') : null);
  let readBase = null;
  if (base !== null) {
    let sha;
    try { sha = execFileSync('git', ['rev-parse', '--verify', '--quiet', `${base}^{commit}`], { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim(); } catch { sha = ''; }
    if (!sha) throw new Error(`unknown base ref ${base}`);
    readBase = (path) => readAtCommit(root, sha, path);
  }
  return checkRelationships({ readHead, readBase });
}

export function runRelationshipsCli(argv, { root }) {
  const [command, flag, ref, ...rest] = argv;
  if (command !== 'check' || rest.length || (flag !== undefined && (flag !== '--base' || !ref))) throw new Error(relationshipsUsage);
  return { problems: runRelationshipsCheck({ root: resolve(root), base: flag ? ref : null }) };
}

function defaultProvider(env) {
  if (env.DIVISION_SOURCE_APP !== 'enabled') return null;
  if (!env.GH_SOURCE_TOKEN) throw new Error('GH_SOURCE_TOKEN is required when DIVISION_SOURCE_APP is enabled');
  return githubGrantProvider({ token: env.GH_SOURCE_TOKEN });
}

function argumentsFor(argv) {
  const [command, ...args] = argv;
  if (!['build', 'check'].includes(command)) throw new Error('usage: node src/cli.mjs build|check [--checkout owner/name=/absolute/path]...');
  const overrides = new Map();
  for (let i = 0; i < args.length; i++) {
    if (args[i] !== '--checkout' || i + 1 >= args.length) throw new Error(`unexpected argument ${args[i]}`);
    const entry = args[++i];
    const at = entry.indexOf('=');
    if (at < 1 || at === entry.length - 1) throw new Error('--checkout requires owner/name=/absolute/path');
    const id = entry.slice(0, at);
    if (overrides.has(id)) throw new Error(`duplicate --checkout for ${id}`);
    overrides.set(id, entry.slice(at + 1));
  }
  return { command, overrides };
}

export async function runCli(argv, options = {}) {
  const root = resolve(options.root ?? process.cwd());
  const env = options.env ?? process.env;
  const { command, overrides } = argumentsFor(argv);
  const { namespace, usageKinds = USAGE_KINDS } = loadDivision(root);
  const configuredSources = loadSources(join(root, 'sources.json'));
  const registeredIds = new Set(configuredSources.map((source) => source.id));
  const retiredIds = loadRetired(join(root, 'sources.json'));
  const published = readPublishedState(root);
  const retiredState = readPublishedState(root, (source) => retiredIds.has(source.id));
  for (const id of retiredIds) {
    if (!retiredState.has(id)) throw new Error(`${id}: a source with no published version cannot be retired`);
    if (retiredState.get(id).origin !== 'granted' && !registeredIds.has(id)) throw new Error(`${id}: a retired registered source keeps its sources.json entry`);
    published.delete(id);
  }
  const publishedUsage = readPublishedUsage(root);
  const log = options.log ?? ((line) => console.error(`division ontology: ${line}`));
  const grantProvider = 'grantProvider' in options ? options.grantProvider : defaultProvider(env);
  if (!grantProvider && [...published.keys()].some((id) => !registeredIds.has(id))) {
    throw new Error('the committed catalog holds granted sources but no source-read App is configured');
  }
  const discovery = grantProvider ? await discoverGrants(grantProvider, { registeredIds, excludeRepository: env.GITHUB_REPOSITORY }) : { selection: 'selected', repositories: [] };
  discovery.repositories = discovery.repositories.filter((repository) => !retiredIds.has(repository.id));
  const discovered = new Set(discovery.repositories.map((repository) => repository.id));
  for (const id of overrides.keys()) if (!registeredIds.has(id) && !retiredIds.has(id) && !discovered.has(id)) throw new Error(`checkout override ${id} is not in sources.json`);
  const coreQuads = parseTurtle(readFileSync(join(root, 'core/ontology.ttl'), 'utf8'), namespace);
  const sources = [];
  const links = [];
  const usageEntries = [];
  for (const kind of kindsOutsideKit(usageKinds)) log(`usage kinds: ${kind} is not an Ontology Kit kind`);
  const bindingEvidence = readBindingEvidence(root, log);
  const addLinks = (source) => {
    if (!source.linksPath) return;
    const sourceLinks = loadLinks(join(root, source.linksPath));
    if (sourceLinks.some((link) => link.source !== source.id)) throw new Error(`${source.linksPath}: source does not match ${source.id}`);
    links.push(...sourceLinks);
  };
  const retiredRows = [];
  for (const [id, { commit, namespace: held, quads, graph }] of retiredState) {
    const source = configuredSources.find((item) => item.id === id), origin = source ? 'registered' : 'granted';
    sources.push({ id, namespace: held, commit, quads, graph, origin, retired: true });
    // A registered source's consent is in sources.json, so a steward can still withdraw it.
    const consent = source ? registeredConsent(source) : { ok: true };
    for (const warning of consent.warnings ?? []) log(`${id}: ${warning}`);
    const usage = consent.ok ? carryStaleUsage(publishedUsage, id, commit) : notPublished(consent.reason);
    usageEntries.push({ id, origin, url: source?.url ?? `https://github.com/${id}`, commit, stale: false, usage });
    if (source) addLinks(source);
    else retiredRows.push({ source: id, status: 'retired', attemptedCommit: null, publishedCommit: commit });
  }
  for (const source of configuredSources) {
    if (retiredIds.has(source.id)) continue;
    const resolved = resolveSource(source, overrides);
    try {
      const { commit, directory: checkout } = resolved;
      const sourceLog = (line) => log(`${source.id}: ${line}`);
      const quads = readSourceOntology(source, checkout, commit);
      const graph = collectSourceGraph({ id: source.id, origin: 'registered', namespace: source.namespace, checkout, commit, bindingEvidence, log: sourceLog });
      sources.push({ id: source.id, namespace: source.namespace, commit, quads, graph });
      const usage = projectSourceUsage({ collected: graph, consent: registeredConsent(source), log: sourceLog, usageKinds });
      usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit, stale: false, usage });
      addLinks(source);
    } finally { resolved.cleanup(); }
  }
  const reservedNamespaces = new Map([[namespace, 'division core'], ...configuredSources.map((source) => [source.namespace, source.id]), ...[...retiredState].map(([id, state]) => [state.namespace, id])]);
  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log, divisionNamespace: namespace, usageKinds, bindingEvidence });
  const granted = classifyGrantedSources({ discovery, outcomes, published, registeredIds, reservedNamespaces });
  const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: [...granted.rows, ...retiredRows].sort((a, b) => (a.source < b.source ? -1 : 1)) });
  const importedUsage = new Map(outcomes.map((outcome) => [outcome.id, outcome.usage]));
  for (const source of granted.sources) {
    const usage = source.stale ? carryStaleUsage(publishedUsage, source.id, source.commit) : importedUsage.get(source.id);
    usageEntries.push({ id: source.id, origin: 'granted', url: `https://github.com/${source.id}`, commit: source.commit, stale: source.stale, usage });
  }
  const outputs = await renderOutputs(catalog, quads);
  outputs[GRAPHS_FILE] = await renderGraphs([...sources, ...granted.sources].map(({ id, commit, graph }) => ({ id, commit, statements: graph.statements, cited: graph.cited })));
  outputs[USAGE_FILE] = renderUsage({ namespace, catalogJson: outputs['catalog.json'], sources: usageEntries });
  if (command === 'check') {
    checkOutputs(root, outputs);
    const problems = runRelationshipsCheck({ root });
    if (problems.length) throw new Error(['relationship lists have problems:', ...problems.map(formatProblem)].join('\n'));
  } else writeOutputs(root, outputs);
  return { concepts: catalog.concepts.length, sources: catalog.sources.length, rules: catalog.rules.length, links: catalog.links.length, granted: granted.sources.length };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href && process.argv[2] === 'relationships') {
  try {
    const { problems } = runRelationshipsCli(process.argv.slice(3), { root: process.cwd() });
    if (problems.length) {
      for (const p of problems) console.error(formatProblem(p));
      process.exitCode = 1;
    } else console.log('relationships: ok');
  } catch (error) {
    console.error(`relationships: ${error.message}`);
    process.exitCode = 1;
  }
} else if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    const result = await runCli(process.argv.slice(2));
    console.log(`division ontology: ${result.concepts} concepts, ${result.rules} rules, ${result.links} links from ${result.sources} source(s)`);
  } catch (error) {
    console.error(`division ontology: ${error.message}`);
    process.exitCode = 1;
  }
}
