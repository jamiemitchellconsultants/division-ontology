import test from 'node:test';
import assert from 'node:assert/strict';
import { declaredNamespace, formatProblem, parseDeclarationFile, validateDeclarations } from '../src/relationships.mjs';

const DIV = 'https://example.test/division#';
const opts = { file: 'sources.json (fixture/a)', coreNamespace: DIV, otherNamespaces: ['https://example.test/b#'] };
const messages = (value) => validateDeclarations(value, opts).problems.map(formatProblem);

test('a valid declaration names a division and a namespace', () => {
  const { declarations, problems } = validateDeclarations([{ division: DIV, namespace: 'https://example.test/a#' }, { division: 'https://other.test/div#', namespace: 'https://example.test/a#' }], opts);
  assert.deepEqual(problems, []);
  assert.equal(declaredNamespace(declarations, DIV), 'https://example.test/a#');
  assert.equal(declaredNamespace(declarations, 'https://nobody.test/#'), null);
});

test('invalid declarations are reported and yield no declarations', () => {
  assert.match(messages({})[0], /relationshipNames: must be a list/);
  assert.match(messages([{ division: DIV }])[0], /namespace must be an HTTP IRI/);
  assert.match(messages([{ division: 'urn:x', namespace: 'https://example.test/a#' }])[0], /division must be an HTTP IRI/);
  assert.match(messages([{ division: DIV, namespace: DIV }])[0], /must not be the core namespace/);
  assert.match(messages([{ division: DIV, namespace: 'https://example.test/b#' }])[0], /must not be another source's namespace/);
  assert.match(messages([{ division: DIV, namespace: 'https://example.test/a#' }, { division: DIV, namespace: 'https://example.test/c#' }]).join('\n'), /names the same division twice/);
  assert.match(messages([{ division: DIV, namespace: 'https://example.test/a#', extra: 1 }])[0], /must be an object with division and namespace/);
  assert.deepEqual(validateDeclarations([{ division: DIV }], opts).declarations, []);
});

test('a granted declaration file has schemaVersion 1 and only relationshipNames', () => {
  const ok = JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: 'https://example.test/a#' }] });
  assert.equal(declaredNamespace(parseDeclarationFile(ok, opts).declarations, DIV), 'https://example.test/a#');
  for (const bad of ['{', '[]', JSON.stringify({ schemaVersion: 2, relationshipNames: [] }), JSON.stringify({ schemaVersion: 1, relationshipNames: [], more: true })]) {
    assert.ok(parseDeclarationFile(bad, opts).problems.length > 0, bad);
  }
});
