import test from 'node:test';
import assert from 'node:assert/strict';
import { GIT_MAX_BUFFER_ENV, gitMaxBuffer } from '../src/c4/git.mjs';
import { InfrastructureError } from '../src/errors.mjs';
import { projectSourceUsage } from '../src/usage.mjs';
import { createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const MIB = 1024 * 1024;

test('ADR 0064: git output is read with a 1 GiB buffer by default, or the MiB the environment sets', () => {
  assert.equal(gitMaxBuffer({}), 1024 * MIB);
  assert.equal(gitMaxBuffer({ [GIT_MAX_BUFFER_ENV]: '' }), 1024 * MIB);
  assert.equal(gitMaxBuffer({ [GIT_MAX_BUFFER_ENV]: '2048' }), 2048 * MIB);
  for (const value of ['0', '-1', '1.5', 'lots', ' 64']) {
    assert.throws(() => gitMaxBuffer({ [GIT_MAX_BUFFER_ENV]: value }), (error) => error instanceof InfrastructureError && error.message.includes(GIT_MAX_BUFFER_ENV), value);
  }
});

test('ADR 0064: output beyond the buffer fails the build and names the variable, never making the graph invalid', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] = `# ${'x'.repeat(2 * MIB)}\n${files['graph/graph.ttl']}`;
  const source = createGraphSource(files);
  const before = process.env[GIT_MAX_BUFFER_ENV];
  try {
    process.env[GIT_MAX_BUFFER_ENV] = '1';
    assert.throws(() => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }),
      (error) => error instanceof InfrastructureError && error.message.includes(`set ${GIT_MAX_BUFFER_ENV}`));
    process.env[GIT_MAX_BUFFER_ENV] = '8';
    assert.equal(projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }).status, 'available');
  } finally {
    if (before === undefined) delete process.env[GIT_MAX_BUFFER_ENV]; else process.env[GIT_MAX_BUFFER_ENV] = before;
    source.cleanup();
  }
});
