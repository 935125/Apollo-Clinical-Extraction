import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const base = process.env.APOLLO_WORKSPACE_E2E_URL;
const evidence = process.env.APOLLO_BROWSER_EVIDENCE;
assert(base && /^http:\/\/127\.0\.0\.1:\d+$/.test(base) && evidence, 'Use the isolated synthetic backend harness.');
fs.mkdirSync(evidence, { recursive: true });
const browser = await chromium.launch({ headless: true });
try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto(base);
  await page.locator('#op-search').fill('SYN-OP-20');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('#op option').length === 3);

  for (const id of ['1', '2']) {
    await page.locator('#op').selectOption(JSON.stringify(['SYN-OP-20', id]));
    await page.waitForFunction(() => !document.querySelector('.extract-button').disabled);
    const response = page.waitForResponse(r => r.url().endsWith('/clinical-workspace/extract') && r.request().method() === 'POST');
    await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
    const result = await (await response).json();
    assert.equal(result.hospitalSave.status, 'Saved');
    assert.equal(result.hospitalSave.committed, true);
    assert.equal(result.extraction.modelMetadata.sourceIdentity.sourceSystem, 'ehis.opemrnotes_nlp');
    assert.equal(result.extraction.modelMetadata.sourceIdentity.opNumber, 'SYN-OP-20');
    assert.equal(result.extraction.modelMetadata.sourceIdentity.opNoteId, id);
    await page.locator('.hospital-status[data-hospital-status="saved"]').waitFor();
    assert.equal(await page.locator('.accordion-toggle').count(), 5);
    await page.screenshot({ path: path.join(evidence, `ehis-encounter-${id}.png`), fullPage: true });
  }
  const counters = await (await page.request.get(base + '/__test/counters')).json();
  assert.equal(counters.foundryCalls, 2);
  assert.deepEqual(errors, []);
  fs.writeFileSync(path.join(evidence, 'exact-encounter-checks.json'), JSON.stringify({ passed: true, synthetic: true, op: 'SYN-OP-20', notes: ['1', '2'], counters }, null, 2));
} finally { await browser.close(); }
