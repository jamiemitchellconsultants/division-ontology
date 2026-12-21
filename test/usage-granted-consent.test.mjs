import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { symlinkSync } from 'node:fs';
import { join } from 'node:path';
import { GRANTED_CONSENT_PATH, parseGrantedConsent, readGrantedConsent } from '../src/usage.mjs';
import { createGraphSource } from './fixtures/usage/source-graph.mjs';

const git = (args, cwd) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
const absent = { ok: false, reason: 'consent-absent' };
const invalid = { ok: false, reason: 'consent-invalid' };

const NS = 'https://division.example/ontology#';
const OTHER = 'https://other.example/ontology#';
const parse = (text) => parseGrantedConsent(text, { namespace: NS });

test('ADR 0061: schemaVersion 1 and a boolean publishUsage give a clear answer', () => {
  assert.deepEqual(parse('{"schemaVersion":1,"publishUsage":true}'), { ok: true });
  assert.deepEqual(parse('{"publishUsage":true,"schemaVersion":1}'), { ok: true });
  assert.deepEqual(parse('{"schemaVersion":1,"publishUsage":false}'), absent);
  assert.deepEqual(parse(null), absent);
});

test('B25: content without a clear yes or no is consent-invalid, and the warning says why', () => {
  const cases = [
    ['', 'is not valid JSON'], ['not json', 'is not valid JSON'],
    ['[]', 'must hold a JSON object, not a list'], ['null', 'must hold a JSON object, not a null'], ['true', 'not a boolean'],
    ['{"publishUsage":true}', 'schemaVersion must be 1'], ['{"schemaVersion":2,"publishUsage":true}', 'schemaVersion must be 1'],
    ['{"schemaVersion":"1","publishUsage":true}', 'schemaVersion must be 1'],
    ['{"schemaVersion":1}', 'publishUsage must be true or false'], ['{"schemaVersion":1,"publishUsage":"true"}', 'publishUsage must be true or false'],
    ['{"schemaVersion":1,"publishUsage":true,"divisions":"x"}', 'divisions must be a list'],
    ['{"schemaVersion":1,"publishUsage":true,"divisions":[1]}', 'divisions must be a list'],
  ];
  for (const [text, why] of cases) {
    const consent = parse(text);
    assert.equal(consent.ok, false, text);
    assert.equal(consent.reason, 'consent-invalid', text);
    assert.equal(consent.warnings.length, 1, text);
    assert.match(consent.warnings[0], /^consent-invalid: \.division-usage\.json /, text);
    assert.ok(consent.warnings[0].includes(why), `${text}: ${consent.warnings[0]}`);
  }
});

test('B25: keys the division does not use keep the answer, and the warning names them', () => {
  assert.deepEqual(parse('{"schemaVersion":1,"publishUsage":true,"note":"reviewed by A","contact":"x"}'),
    { ok: true, warnings: ['consent: .division-usage.json keys not used: contact, note'] });
  assert.deepEqual(parse('{"schemaVersion":1,"publishUsage":false,"note":"later"}'),
    { ok: false, reason: 'consent-absent', warnings: ['consent: .division-usage.json keys not used: note'] });
});

test('B26: a divisions list limits consent to the namespaces it names, matched exactly', () => {
  assert.deepEqual(parse(JSON.stringify({ schemaVersion: 1, publishUsage: true, divisions: [OTHER, NS] })), { ok: true });
  const elsewhere = parse(JSON.stringify({ schemaVersion: 1, publishUsage: true, divisions: [OTHER] }));
  assert.deepEqual(elsewhere, { ok: false, reason: 'consent-absent', warnings: [`consent-absent: .division-usage.json names other divisions, not ${NS}`] });
  assert.equal(parse(JSON.stringify({ schemaVersion: 1, publishUsage: true, divisions: [NS.slice(0, -1)] })).reason, 'consent-absent', 'no normalisation');
  assert.equal(parse(JSON.stringify({ schemaVersion: 1, publishUsage: true, divisions: [] })).reason, 'consent-absent', 'an empty list names no division');
  assert.deepEqual(parse(JSON.stringify({ schemaVersion: 1, publishUsage: false, divisions: [NS] })), absent, 'a no stays a no');
});

function consentOf(files, prepare) {
  const source = createGraphSource(files);
  try {
    let commit = source.commit;
    if (prepare) commit = prepare(source.dir);
    return readGrantedConsent({ checkout: source.dir, commit, git, namespace: NS });
  } finally { source.cleanup(); }
}

test('readGrantedConsent reads the file at the commit', () => {
  assert.deepEqual(consentOf({ [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":true}\n' }), { ok: true });
  assert.equal(consentOf({ [GRANTED_CONSENT_PATH]: JSON.stringify({ schemaVersion: 1, publishUsage: true, divisions: [OTHER] }) }).reason, 'consent-absent');
  assert.deepEqual(consentOf({ 'README.md': 'no consent\n' }), absent);
});

test('readGrantedConsent refuses a file over 16 KiB, a directory and a symbolic link', () => {
  const big = JSON.stringify({ schemaVersion: 1, publishUsage: true }) + ' '.repeat(16384);
  const reasonOf = (consent) => ({ ok: consent.ok, reason: consent.reason });
  assert.deepEqual(reasonOf(consentOf({ [GRANTED_CONSENT_PATH]: big })), invalid);
  assert.match(consentOf({ [GRANTED_CONSENT_PATH]: big }).warnings[0], /larger than 16384 bytes/);
  assert.deepEqual(reasonOf(consentOf({ [`${GRANTED_CONSENT_PATH}/inner.json`]: '{}' })), invalid);
  const linked = consentOf({ 'target.json': '{"schemaVersion":1,"publishUsage":true}' }, (dir) => {
    symlinkSync('target.json', join(dir, GRANTED_CONSENT_PATH));
    git(['add', '-A'], dir);
    git(['-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '-m', 'link'], dir);
    return git(['rev-parse', 'HEAD'], dir).trim();
  });
  assert.deepEqual({ ok: linked.ok, reason: linked.reason }, invalid);
  assert.match(linked.warnings[0], /must be a regular file/);
});

test('review focus 3: a malformed consent file leaves the granted import unchanged and only its usage not published', async () => {
  const { createFixtureDivision } = await import('./fixtures/onboarding/fixture-division.mjs');
  const { importGrantedSources } = await import('../src/granted-sources.mjs');
  const { usageGraphFiles } = await import('./fixtures/usage/source-graph.mjs');
  const division = createFixtureDivision();
  try {
    division.addSource('example/granted');
    division.commitSource('example/granted', { ...usageGraphFiles(), [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":"yes"}' });
    const lines = [];
    const importOf = () => importGrantedSources({ repositories: [{ id: 'example/granted', defaultBranch: 'main', hasConfig: true }], published: new Map(), urlFor: division.urlFor, divisionNamespace: NS, log: (line) => lines.push(line) })[0];
    const malformed = importOf();
    assert.deepEqual(lines, ['example/granted: consent-invalid: .division-usage.json publishUsage must be true or false'], 'B25: the build log names the source and the problem');
    assert.equal(malformed.result.ok, true);
    assert.deepEqual(malformed.usage, { status: 'not-published', reason: 'consent-invalid', leftOut: null, nodes: [], records: [] });
    division.commitSource('example/granted', { [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":true}' });
    const consented = importOf();
    assert.equal(consented.result.ok, true);
    assert.equal(consented.usage.status, 'available');
    assert.equal(consented.result.quads.length, malformed.result.quads.length, 'consent never changes the imported ontology');
  } finally { division.cleanup(); }
});
