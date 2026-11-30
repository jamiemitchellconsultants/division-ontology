import assert from 'node:assert/strict';
import test from 'node:test';
import { verifyImpactRelease, verifyReplay } from '../deploy/workspace/verify-replay.mjs';

const live = {
  generation: 'eb3d64e6-b758-488c-80e7-ef988ec510a8',
  snapshotId: 'a'.repeat(64), throughPosition: 5, stateDigest: 'b'.repeat(64)
};
const rebuilt = { ...live, generation: '47bbb08a-a679-45e0-84d5-d4086af5fc6c' };

function fixture(candidate = rebuilt, active = live) {
  const commands = [];
  async function run(...args) {
    commands.push(args.join(' '));
    if (args[0] === 'describe-current') return JSON.stringify(active);
    if (args[0] === 'replay') return JSON.stringify(candidate);
    if (args[0] === 'verify-impact-release') return JSON.stringify(active);
    if (args[0] === 'activate-replay') active = candidate;
    return '';
  }
  return { commands, run };
}

test('replay checks the fixture, repairs legacy models before pausing, switches an equivalent generation and resumes writes', async () => {
  const { commands, run } = fixture();
  assert.deepEqual(await verifyReplay(run, live.snapshotId), { live, rebuilt, active: rebuilt });
  assert.deepEqual(commands, ['describe-current', 'repair-models', 'writes pause', 'describe-current', 'replay --through 5',
    `activate-replay --generation ${rebuilt.generation} --expect-position 5`, 'describe-current', 'writes resume']);
});

test('replay stops before pausing if the active snapshot is different', async () => {
  const { commands, run } = fixture();
  await assert.rejects(verifyReplay(run, 'c'.repeat(64)), /active fixture snapshot/);
  assert.deepEqual(commands, ['describe-current']);
});

for (const candidate of [{ ...rebuilt, stateDigest: 'c'.repeat(64) }, { ...rebuilt, throughPosition: 6 }]) {
  test(`replay resumes without cutting over after a mismatch (${candidate.throughPosition})`, async () => {
    const { commands, run } = fixture(candidate);
    await assert.rejects(verifyReplay(run, live.snapshotId), /replay comparison failed/i);
    assert.deepEqual(commands, ['describe-current', 'repair-models', 'writes pause', 'describe-current', 'replay --through 5', 'writes resume']);
  });
}


test('impact release backfills and verifies both formats at one journal head before returning a deployment-bound proof', async () => {
  const { commands, run } = fixture();
  const options = {
    deployment: 'fixture-staging', release: 'candidate-image', snapshot: live.snapshotId, drainPath: '/proof/drain.json',
    drain: {
      deployment: 'fixture-staging', release: 'candidate-image', previousPublisher: 'prior-image',
      observationId: 'drain-1', startsDisabled: true, inFlight: 0, observedAt: new Date().toISOString()
    }
  };
  const proof = await verifyImpactRelease(run, options);
  assert.equal(proof.release, options.release);
  assert.equal(proof.deployment, options.deployment);
  assert.equal(proof.replayGeneration, rebuilt.generation);
  assert.deepEqual(commands, ['repair-models', 'describe-current', 'replay --through 5',
    `verify-impact-release --generation ${rebuilt.generation} --expect-position 5 --publisher-drain /proof/drain.json`]);
  const minutes = count => new Date(Date.now() + count * 60_000).toISOString();
  for (const drain of [{ ...options.drain, inFlight: 1 }, { ...options.drain, inFlight: undefined },
    { ...options.drain, deployment: 'different' }, { ...options.drain, release: 'earlier-image' },
    { ...options.drain, previousPublisher: options.release }, { ...options.drain, observedAt: undefined },
    { ...options.drain, observedAt: 'yesterday' }, { ...options.drain, observedAt: minutes(-16) },
    { ...options.drain, observedAt: minutes(2) }]) {
    const attempt = fixture();
    await assert.rejects(verifyImpactRelease(attempt.run, { ...options, drain }), /previous publisher/i);
    assert.deepEqual(attempt.commands, []);
  }
});
