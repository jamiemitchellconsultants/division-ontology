import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { runCli } from '../../../src/cli.mjs';

// What a reader of a workspace snapshot can see, apart from the division commit and catalog digest (feature #478, B12).
const byText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const sorted = (values) => values.map((value) => JSON.stringify(value)).sort(byText).map((text) => JSON.parse(text));

export function snapshotContent(bundle) {
  const read = (role) => bundle.blobs.get(bundle.manifest.files.find((file) => file.role === role).sha256).toString('utf8');
  const division = (text) => text.replaceAll(bundle.manifest.divisionCommit, '<division>').replaceAll(bundle.manifest.catalogSha256, '<catalog>');
  const projection = JSON.parse(division(read('projection')));
  const impactInput = JSON.parse(division(read('impactInput')));
  for (const source of impactInput.sources) {
    for (const table of ['nodes', 'assertions', 'evidence', 'coverage']) source.graph[table] = sorted(source.graph[table]);
  }
  const files = new Map(bundle.manifest.files.filter((file) => file.role === 'graphEvidence')
    .map((file) => [JSON.stringify([file.sourceId, file.path]), bundle.blobs.get(file.sha256).toString('utf8').split('\n')]));
  const citations = [
    ...impactInput.sources.flatMap((source) => source.graph.evidence.map((evidence) => ({ sourceId: source.id, ...evidence }))),
    ...(impactInput.registry?.bindings ?? []).map((binding) => binding.identityEvidence),
  ];
  const citedText = sorted(citations.map(({ sourceId, path, startLine, endLine }) =>
    [sourceId, path, startLine, endLine, files.get(JSON.stringify([sourceId, path])).slice(startLine - 1, endLine).join('\n')]));
  return { sources: bundle.manifest.sources, projection, impactInput, citedText };
}

/** dist/usage.json's sources when every source consents. Leaves the division's working tree changed. */
export async function publishedUsage({ divisionRoot, checkouts }) {
  const manifest = join(divisionRoot, 'sources.json');
  const { sources } = JSON.parse(readFileSync(manifest, 'utf8'));
  writeFileSync(manifest, JSON.stringify({ sources: sources.map((source) => ({ ...source, publishUsage: true })) }));
  await runCli(['build', ...[...checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`])], { root: divisionRoot });
  return JSON.parse(readFileSync(join(divisionRoot, 'dist/usage.json'), 'utf8')).sources;
}
