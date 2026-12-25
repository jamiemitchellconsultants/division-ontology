// Records what the demo division published before source graphs were collected (feature #478, B12 and Q3).
// Run once, on the release before the feature, when snapshots were still built from source checkouts:
//   node test/fixtures/before-source-graphs/record.mjs
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';
import { pinGitEnvironment } from '../deterministic-git.mjs';
import { setup } from '../representative/setup.mjs';
import { buildBundle } from '../../../src/workspace/bundle.mjs';
import { publishedUsage, snapshotContent } from './content.mjs';

pinGitEnvironment();
const directory = mkdtempSync(join(tmpdir(), 'before-source-graphs-'));
try {
  const { divisionRoot, commit, checkouts } = await setup(join(directory, 'demo'), { profile: 'demo' });
  const snapshot = snapshotContent(buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit, checkouts }));
  const combinedSha256 = createHash('sha256').update(readFileSync(join(divisionRoot, 'dist/combined.nq'))).digest('hex');
  const usage = await publishedUsage({ divisionRoot, checkouts });
  writeFileSync(fileURLToPath(new URL('demo.json.gz', import.meta.url)), gzipSync(JSON.stringify({ snapshot, combinedSha256, usage }), { level: 9 }));
} finally { rmSync(directory, { recursive: true, force: true }); }
