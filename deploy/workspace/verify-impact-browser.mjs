import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { AxeBuilder } from '@axe-core/playwright';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'];

async function noSeriousViolations(page, label) {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  const serious = results.violations.filter(v => ['serious', 'critical'].includes(v.impact));
  assert.deepEqual(serious.map(v => v.id), [], `Q6 ${label}`);
  return results.violations.length;
}

// Moves focus with Tab until the control is focused, then activates it with the given key.
async function tabTo(page, locator, key, name) {
  await locator.waitFor();
  for (let i = 0; i < 60 && !(await locator.evaluate(el => el === document.activeElement)); i++) await page.keyboard.press('Tab');
  assert.ok(await locator.evaluate(el => el === document.activeElement), `${name} is reachable with Tab`);
  if (key) await page.keyboard.press(key);
}

async function searchAndTrace(page, origin) {
  await page.goto(origin + '/impact');
  await tabTo(page, page.getByLabel('Change request description'), null, 'Change request description');
  await page.keyboard.type('ecommerce');
  await tabTo(page, page.getByRole('button', { name: 'Search', exact: true }), 'Enter', 'Search');
  const boxes = page.locator('input[type=checkbox]:not([disabled])');
  await boxes.first().waitFor();
  const trace = page.getByRole('button', { name: 'Trace impact' });
  const steps = page.locator('.impact-path .impact-step');
  const supported = Math.min(await boxes.count(), 10);
  for (let i = 0; i < supported; i++) {
    const lead = boxes.nth(i);
    await tabTo(page, lead, 'Space', 'a supported lead');
    assert.ok(await lead.isChecked(), 'Space chooses the focused lead');
    const traced = page.waitForResponse(r => r.url().endsWith('/api/impact/paths'));
    await tabTo(page, trace, 'Enter', 'Trace impact');
    const response = await traced;
    assert.ok(response.ok(), `impact trace returned HTTP ${response.status()}`);
    if ((await response.json()).paths.length) {
      await page.getByRole('heading', { name: 'Impact paths' }).waitFor();
      await steps.first().waitFor();
      return;
    }
    await page.getByText('No paths were found').waitFor();
    await tabTo(page, lead, 'Space', 'the previously selected lead');
  }
  assert.fail('a supported lead must trace to at least one rendered step');
}

// Q6: the impact pages work from the keyboard and have no serious or critical WCAG 2.2 AA violations.
export async function verifyImpactPages({ reader, origin }) {
  const page = await reader.page.context().newPage();
  try {
    await searchAndTrace(page, origin);
    const violations = await noSeriousViolations(page, 'impact pages');
    console.log(JSON.stringify({ check: 'impact-pages', axeViolations: violations, serious: 0 }));
  } finally {
    await page.close();
  }
}

async function addGap(page, code, reason) {
  await tabTo(page, page.getByLabel('Gap code'), null, 'Gap code');
  await page.keyboard.type(code);
  await tabTo(page, page.getByLabel('Gap reason'), null, 'Gap reason');
  await page.keyboard.type(reason);
  await tabTo(page, page.getByRole('button', { name: 'Add gap' }), 'Enter', 'Add gap');
  await page.getByText(reason, { exact: false }).first().waitFor();
}

async function previewDraft(page, origin, requestId, gapReason) {
  await searchAndTrace(page, origin);
  await tabTo(page, page.getByLabel('Change request id'), null, 'Change request id');
  await page.keyboard.type(requestId);
  await tabTo(page, page.getByRole('button', { name: 'Start assessment' }), 'Enter', 'Start assessment');
  await page.getByRole('heading', { name: 'Draft impact assessment' }).waitFor();
  await tabTo(page, page.getByRole('button', { name: 'Confirm' }).first(), 'Enter', 'Confirm');
  await page.getByText('Confirmed', { exact: true }).first().waitFor();
  await addGap(page, 'verify-routing', gapReason);
  const pending = page.waitForResponse(response => response.url().endsWith('/api/assessments/preview'));
  await tabTo(page, page.getByRole('button', { name: 'Preview' }), 'Enter', 'Preview');
  const response = await pending;
  assert.ok(response.ok(), `assessment preview returned HTTP ${response.status()}`);
  const preview = await response.json();
  assert.ok(preview.markdown.includes(gapReason), 'the preview includes the unresolved gap');
  const href = await page.getByRole('link', { name: 'Download Markdown' }).getAttribute('href');
  assert.equal(href, 'data:text/markdown;charset=utf-8;base64,' + Buffer.from(preview.markdown).toString('base64'),
    'the draft download holds the previewed Markdown');
  return preview;
}

// B18, B20, B22 and Q5. Store hashes in the fixture state so persistence can be checked without logging evidence.
async function describeAssessment(reader, path) {
  const { frozen, markdown, version } = await reader.request('/api' + path);
  const download = await reader.request('/api' + path + '/markdown');
  assert.equal(download, markdown, 'the download equals the saved Markdown');
  const sha256 = value => createHash('sha256').update(value).digest('hex');
  return { path, version, frozenSha256: sha256(JSON.stringify(frozen)), markdownSha256: sha256(download) };
}

export async function verifyAssessmentPersistence(reader, expected) {
  assert.deepEqual(await describeAssessment(reader, expected.path), expected,
    'the saved assessment and Markdown survived restart or replay');
  console.log(JSON.stringify({ check: 'impact-assessment-persistence', version: expected.version }));
}

// B17–B22, B31 and Q6 on the deployed Order Fulfilment fixture.
export async function verifyAssessmentPages({ manager, reader, origin }) {
  const draft = await manager.page.context().newPage();
  const opened = await reader.page.context().newPage();
  const requestId = `CR-verify-${Date.now()}`;
  const gapReason = 'Confirm the synthetic routing decision with the source owner.';
  const revisionReason = 'Check the revised synthetic routing decision.';
  try {
    const readerPreview = await previewDraft(opened, origin, requestId, gapReason);
    assert.equal(await opened.getByRole('button', { name: 'Save' }).count(), 0, 'the reader draft has no Save button');
    await reader.request('/api/assessments', { snapshotId: readerPreview.snapshotId, record: readerPreview.frozen.record }, 403);
    assert.ok(await opened.getByRole('link', { name: 'Download Markdown' }).isVisible(), 'the reader can still export after a refused save');
    const before = await reader.request('/api/assessments');
    assert.ok(before.assessments.every(row => row.requestId !== requestId), 'preview does not save the assessment');

    const preview = await previewDraft(draft, origin, requestId, gapReason);
    const draftViolations = await noSeriousViolations(draft, 'assessment draft page');

    await tabTo(draft, draft.getByRole('button', { name: 'Save' }), 'Enter', 'Save');
    await draft.waitForURL(/\/assessments\/[0-9a-f-]{36}$/);
    await draft.getByRole('heading', { name: 'History' }).waitFor();
    const savedUrl = draft.url();
    const path = new URL(savedUrl).pathname;
    const savedViolations = await noSeriousViolations(draft, 'saved assessment page');

    await opened.goto(savedUrl);
    await opened.getByRole('heading', { name: `Impact assessment: ${requestId}` }).waitFor();
    assert.equal(await opened.getByRole('button', { name: 'Edit' }).count(), 0, 'a reader sees no Edit button');
    assert.equal(await opened.getByRole('button', { name: /approve|sign[- ]?off/i }).count(), 0, 'no approval control (B31)');
    const saved = await reader.request('/api' + path);
    assert.deepEqual(saved.frozen, preview.frozen, 'a separate reader opens the same frozen content');
    assert.equal(saved.markdown, preview.markdown);
    assert.ok(saved.author.subject && Number.isFinite(Date.parse(saved.savedAt)), 'a save records its author and time');
    const list = await reader.request('/api/assessments');
    assert.ok(list.assessments.some(row => row.id === saved.id && row.requestId === requestId &&
      row.author.subject === saved.author.subject && row.savedAt === saved.savedAt && row.snapshotId === saved.snapshotId),
      'the saved list identifies the new assessment');

    await tabTo(draft, draft.getByRole('button', { name: 'Edit' }), 'Enter', 'Edit');
    await addGap(draft, 'verify-revision', revisionReason);
    await tabTo(draft, draft.getByRole('button', { name: 'Save' }), 'Enter', 'Save revision');
    await draft.getByRole('button', { name: 'Show version 2' }).waitFor();
    const { revisions } = await reader.request('/api' + path + '/revisions');
    assert.deepEqual(revisions.map(({ version }) => version), [1, 2], 'history retains both versions');
    assert.ok(revisions.every(({ editor, editedAt }) => editor.subject === saved.author.subject &&
      Number.isFinite(Date.parse(editedAt))), 'each version has its editor and time');
    const first = await reader.request('/api' + path + '/revisions/1');
    assert.deepEqual(first.frozen, saved.frozen, 'the first revision retains the original content');
    const revised = await reader.request('/api' + path);
    assert.ok(revised.markdown.includes(revisionReason), 'the current revision includes the amended finding');
    console.log(JSON.stringify({ check: 'assessment-pages', draftViolations, savedViolations, serious: 0 }));
    return await describeAssessment(reader, path);
  } finally {
    await draft.close();
    await opened.close();
  }
}
