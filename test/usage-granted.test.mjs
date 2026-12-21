import test from 'node:test';
import assert from 'node:assert/strict';
import { coreNamespace as namespace, createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';
import { GRANTED_CONSENT_PATH } from '../src/usage.mjs';
import { validateProjection } from '../src/usage-format.mjs';

const ID = 'example/granted';
const consent = (publishUsage, more = {}) => ({ [GRANTED_CONSENT_PATH]: `${JSON.stringify({ schemaVersion: 1, publishUsage, ...more })}\n` });
const quiet = { log: () => {} };
const entryOf = (division) => JSON.parse(division.dist('usage.json')).sources.find((s) => s.id === ID);

function grantedDivision(files) {
  const division = createFixtureDivision();
  division.addSource(ID);
  division.commitSource(ID, files);
  division.grant(ID);
  return division;
}

test('B13: a granted owner opts in with .division-usage.json, without any change to the division', async () => {
  const division = grantedDivision({ ...usageGraphFiles(), ...consent(true) });
  try {
    await division.run('build', quiet);
    const entry = entryOf(division);
    assert.deepEqual(validateProjection(JSON.parse(division.dist('usage.json'))), []);
    assert.deepEqual({ origin: entry.origin, url: entry.url, stale: entry.stale, status: entry.status },
      { origin: 'granted', url: `https://github.com/${ID}`, stale: false, status: 'available' });
    assert.equal(entry.records.length, 5);
    assert.equal(entry.commit, division.head(ID));
    assert.equal(division.catalog().importStatus.find((row) => row.source === ID).status, 'current');
  } finally { division.cleanup(); }
});

test('B11: a granted source without the consent file is not published', async () => {
  const division = grantedDivision(usageGraphFiles());
  try {
    await division.run('build', quiet);
    assert.deepEqual({ status: entryOf(division).status, reason: entryOf(division).reason }, { status: 'not-published', reason: 'consent-absent' });
  } finally { division.cleanup(); }
});

test('B14: withdrawing consent removes the records from the next projection', async () => {
  const division = grantedDivision({ ...usageGraphFiles(), ...consent(true) });
  try {
    await division.run('build', quiet);
    assert.equal(entryOf(division).status, 'available');
    division.commitSource(ID, consent(false));
    await division.run('build', quiet);
    assert.deepEqual({ status: entryOf(division).status, reason: entryOf(division).reason, records: entryOf(division).records },
      { status: 'not-published', reason: 'consent-absent', records: [] });
    division.commitSource(ID, { [GRANTED_CONSENT_PATH]: null });
    await division.run('build', quiet);
    assert.equal(entryOf(division).status, 'not-published');
    await division.run('check', quiet);
  } finally { division.cleanup(); }
});

test('B26: consent that names divisions publishes only in those divisions', async () => {
  const named = grantedDivision({ ...usageGraphFiles(), ...consent(true, { divisions: [namespace] }) });
  try {
    await named.run('build', quiet);
    assert.equal(entryOf(named).status, 'available');
  } finally { named.cleanup(); }
  const other = grantedDivision({ ...usageGraphFiles(), ...consent(true, { divisions: ['https://other.example/ontology#'] }) });
  try {
    const lines = [];
    await other.run('build', { log: (line) => lines.push(line) });
    assert.deepEqual({ status: entryOf(other).status, reason: entryOf(other).reason, records: entryOf(other).records },
      { status: 'not-published', reason: 'consent-absent', records: [] });
    assert.deepEqual(lines.filter((line) => line.startsWith(`${ID}: `)),
      [`${ID}: consent-absent: .division-usage.json names other divisions, not ${namespace}`]);
    await other.run('check', quiet);
  } finally { other.cleanup(); }
});
