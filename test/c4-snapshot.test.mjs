import test from 'node:test';
import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {rmSync} from 'node:fs';
import {withPilotFixture} from './fixtures/c4/fixture-repos.mjs';
import {loadSnapshot} from '../src/c4/snapshot.mjs';
import {readAtCommit} from '../src/c4/git.mjs';
test('snapshot uses published bytes and pinned source commits', async () => {
  await withPilotFixture(async f => {
    const s = loadSnapshot(f);
    const raw = readAtCommit(f.divisionRoot,f.catalogCommit,'dist/catalog.json');
    assert.equal(s.id.catalogSha256,createHash('sha256').update(raw).digest('hex'));
    assert.deepEqual(s.id.sources,[{id:'fixture/Alpha',commit:f.sourceCommits.alpha},{id:'fixture/Beta',commit:f.sourceCommits.beta}]);
    assert.equal(s.sources.get('fixture/Beta').graphState.status,'available');
  });
});
test('B11: a snapshot reads no source checkout, whatever state the checkouts are in', async () => {
  await withPilotFixture(async f => {
    const before = loadSnapshot(f);
    for (const checkout of f.checkouts.values()) rmSync(checkout, {recursive:true});
    assert.deepEqual(loadSnapshot(f), before);
  });
});
test('unavailable source commit fails closed', async () => {
  await withPilotFixture(async f => { assert.throws(()=>readAtCommit(f.checkouts.get('fixture/Alpha'),'0'.repeat(40),'README.md'),/commit/i); });
});
