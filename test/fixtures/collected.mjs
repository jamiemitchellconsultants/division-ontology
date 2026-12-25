import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { GRAPHS_FILE, renderGraphs } from '../../src/collected-graph-format.mjs';
import { collectSourceGraph, readBindingEvidence } from '../../src/collected-graphs.mjs';

/** Collects the graphs of a fixture division whose catalog is written by hand, as the build would. Commit afterwards. */
export async function publishCollected(divisionRoot, checkouts) {
  const path = join(divisionRoot, 'dist/catalog.json'), catalog = JSON.parse(readFileSync(path, 'utf8'));
  const bindingEvidence = existsSync(join(divisionRoot, 'c4')) ? readBindingEvidence(divisionRoot) : [];
  const entries = catalog.sources.map(({ id, commit, namespace, origin = 'registered' }) =>
    ({ id, commit, ...collectSourceGraph({ id, origin, namespace, checkout: checkouts.get(id), commit, bindingEvidence }) }));
  catalog.sources = catalog.sources.map((source, index) => ({ ...source, graph: entries[index].state }));
  writeFileSync(path, JSON.stringify(catalog));
  writeFileSync(join(divisionRoot, 'dist', GRAPHS_FILE), await renderGraphs(entries));
}
