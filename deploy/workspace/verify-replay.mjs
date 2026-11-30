import { execFile } from 'node:child_process';
import { readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { promisify } from 'node:util';

const exec = promisify(execFile);
const digest = /^[a-f0-9]{64}$/;
const generation = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/;

export async function describeFixture(run, snapshot) {
  if (!digest.test(snapshot)) throw new Error('Supply the expected fixture snapshot digest.');
  const report = JSON.parse(await run('describe-current'));
  if (report.snapshotId !== snapshot) throw new Error('The active fixture snapshot does not match the expected digest.');
  if (!generation.test(report.generation) || !digest.test(report.stateDigest) ||
      !Number.isSafeInteger(report.throughPosition) || report.throughPosition < 1) {
    throw new Error('The worker returned an invalid projection report.');
  }
  return report;
}

function sameState(a, b) {
  return a.snapshotId === b.snapshotId && a.stateDigest === b.stateDigest && a.throughPosition === b.throughPosition;
}

export async function verifyReplay(run, snapshot, record = () => {}) {
  await describeFixture(run, snapshot);
  // Repair pauses itself while writes are paused, so legacy snapshots must be repaired before the pause.
  await run('repair-models');
  let failure;
  try {
    await run('writes', 'pause');
    const live = await describeFixture(run, snapshot);
    record('live', live);
    const position = String(live.throughPosition);
    const rebuilt = JSON.parse(await run('replay', '--through', position));
    record('rebuilt', rebuilt);
    if (!generation.test(rebuilt.generation) || live.generation === rebuilt.generation || !sameState(live, rebuilt)) {
      throw new Error('Replay comparison failed. The rebuilt projection was not activated.');
    }
    await run('activate-replay', '--generation', rebuilt.generation, '--expect-position', position);
    const active = await describeFixture(run, snapshot);
    record('active', active);
    if (active.generation !== rebuilt.generation || !sameState(active, rebuilt)) {
      throw new Error('The active projection does not match the replay cutover report.');
    }
    return { live, rebuilt, active };
  } catch (error) {
    failure = error;
    throw error;
  } finally {
    try {
      await run('writes', 'resume');
    } catch (error) {
      throw new AggregateError([failure, error].filter(Boolean),
        `Failed to confirm writes resumed. Run the fixture replay worker with writes resume.${failure ? ` Earlier failure: ${failure.message}` : ''}`);
    }
  }
}

const drainMaximumAgeMs = 15 * 60_000;
const drainClockSkewMs = 60_000;

export async function verifyImpactRelease(run, { snapshot, deployment, release, drainPath, drain, now = Date.now() }) {
  if (!deployment?.trim() || !release?.trim() || drain?.deployment !== deployment ||
      drain.release !== release || !drain.previousPublisher?.trim() || !drain.observationId?.trim() ||
      drain.previousPublisher === release || drain.startsDisabled !== true || drain.inFlight !== 0) {
    throw new Error('Supply matching deployment evidence that the previous publisher stopped accepting work and drained.');
  }
  const observedAt = typeof drain.observedAt === 'string' ? Date.parse(drain.observedAt) : NaN;
  if (!Number.isFinite(observedAt) || observedAt > now + drainClockSkewMs || now - observedAt > drainMaximumAgeMs) {
    throw new Error('Observe the previous publisher drain again within 15 minutes of verifying the release.');
  }
  await run('repair-models');
  const live = await describeFixture(run, snapshot);
  const head = String(live.throughPosition);
  const rebuilt = JSON.parse(await run('replay', '--through', head));
  if (!generation.test(rebuilt.generation) || live.generation === rebuilt.generation || !sameState(live, rebuilt))
    throw new Error('The replay and live snapshots must match at the same head.');
  const verified = JSON.parse(await run('verify-impact-release', '--generation', rebuilt.generation,
    '--expect-position', head, '--publisher-drain', drainPath));
  if (verified.generation !== live.generation || !sameState(live, verified))
    throw new Error('The verified impact release does not match the live snapshot and head.');

  return { deployment, release, observationId: drain.observationId, previousPublisher: drain.previousPublisher,
    replayGeneration: rebuilt.generation, ...verified };
}

async function main(args) {
  const [first, ...rest] = args;
  if (first === 'impact-release') {
    const [deployment, release, snapshot, drainPath, proofPath, ...compose] = rest;
    if (!drainPath || !proofPath || resolve(drainPath) === resolve(proofPath) || compose[0] !== 'compose')
      throw new Error('Supply impact-release DEPLOYMENT RELEASE SNAPSHOT DRAIN.json PROOF.json compose [options].');
    const drain = JSON.parse(await readFile(drainPath, 'utf8'));
    const mount = '/tmp/workspace-publisher-drain.json';
    const run = (...worker) => composeRun(compose, ['--volume', `${resolve(drainPath)}:${mount}:ro`], worker);
    const proof = await verifyImpactRelease(run, { snapshot, deployment, release, drainPath: mount, drain });
    await writeFile(proofPath, JSON.stringify(proof, null, 2) + '\n', { flag: 'wx' });
    return proof;
  }

  if (rest[0] !== 'compose') throw new Error('Supply a snapshot digest followed by Docker Compose arguments.');
  return verifyReplay((...worker) => composeRun(rest, [], worker), first);
}

async function composeRun(compose, options, worker) {
  return (await exec('docker', [...compose, 'run', '--rm', '--no-deps', '-T', ...options, 'replay', ...worker],
    { timeout: 300_000 })).stdout;
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
  try {
    console.log(JSON.stringify(await main(process.argv.slice(2))));
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
