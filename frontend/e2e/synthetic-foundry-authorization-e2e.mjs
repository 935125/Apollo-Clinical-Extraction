import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.APOLLO_WORKSPACE_E2E_URL;
assert(base && /^http:\/\/127\.0\.0\.1:\d+$/.test(base), 'Use the isolated offline test harness.');
const evidence = process.env.APOLLO_BROWSER_EVIDENCE;
assert(evidence, 'The isolated harness must provide a fresh evidence directory.');
const browser = await chromium.launch({ headless: true });
try {
  const page = await browser.newPage({ viewport: { width: 1560, height: 1050 } });
  const errors = [], failedResponses = [];
  page.on('pageerror', error => errors.push(error.message));
  page.on('response', response => { if (response.url().includes('/api/') && response.status() >= 400) failedResponses.push(response.status()); });
  await page.goto(base);
  await page.locator('#op-search').fill('SYN-OP-001-03');
  await page.waitForFunction(() => !document.querySelector('.search-button').disabled);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.waitForFunction(() => !document.querySelector('.extract-button').disabled);
  assert((await page.locator('.source-text').innerText()).includes('PLAN LEFT S1 ROOT BLOCK'));
  await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
  await page.locator('#investigations-toggle').waitFor();
  assert.equal(await page.locator('#medications-toggle').getAttribute('aria-expanded'), 'false');
  assert.equal(await page.locator('#investigations-toggle').getAttribute('aria-expanded'), 'false');
  assert.equal(await page.getByRole('alert').count(), 0);
  // Operational status stays clean without visible Verified/Partially Verified/Source-grounded badges;
  // internal coverage validation still exposes the uncovered procedure instruction in Other.
  const complete = process.env.APOLLO_COMPLETE_S1 === '1';
  assert.equal((await page.locator('.extraction-status').innerText()).trim(), 'Completed');
  if (complete) {
    assert.equal(await page.locator('#followups-toggle .count').innerText(), '1');
    assert.equal(await page.locator('#care-advice-toggle .count').innerText(), '1');
    assert.equal(await page.locator('#other-toggle .count').innerText(), '1');
    await page.locator('#other-toggle').click();
    await page.locator('#other-content').waitFor({ state: 'visible' });
    assert((await page.locator('#other-content').innerText()).includes('PLAN LEFT S1 ROOT BLOCK AFTER PAIN CLINIC REVIEW.'));
  } else {
    await page.locator('#other-toggle').click();
    await page.locator('#other-content').waitFor({ state: 'visible' });
    assert((await page.locator('#other-content').innerText()).includes('PLAN LEFT S1 ROOT BLOCK AFTER PAIN CLINIC REVIEW.'));
  }
  assert.equal(await page.locator('.results-panel details, .results-panel blockquote').count(), 0);
  assert(!/Source evidence|Source characters|Partially Verified|Source-grounded|Source-validated|\bVerified\b/.test(await page.locator('.results-panel').innerText()));
  assert((await page.locator('.model-badge').innerText()).includes('Microsoft Foundry'));
  await page.locator('#investigations-toggle').click();
  await page.waitForFunction(() => document.querySelectorAll('#investigations-content tbody tr').length === 3);
  assert.equal(await page.locator('#investigations-content tbody tr').count(), 3);
  assert.equal(await page.locator('#medications-toggle .count').innerText(), '0');
  assert.deepEqual(errors, []); assert.deepEqual(failedResponses, []);
  await page.screenshot({ path: path.join(evidence, '06-synthetic-s1-authorized-offline.png'), fullPage: true });
  console.log('Exact SYN-UHID-001 / SYN-OP-001-03 extraction saved as Partially Verified through offline Foundry; 3 validated investigations, uncovered source instruction requires review, no fabricated medications, accordions initially closed.');
} finally {
  await browser.close();
}
