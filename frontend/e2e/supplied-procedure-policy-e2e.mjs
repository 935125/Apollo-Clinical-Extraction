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
  const errors = []; page.on('pageerror', error => errors.push(error.message));
  await page.goto(base);
  await page.locator('#op-search').fill('SYN-OP-20');
  await page.waitForFunction(() => !document.querySelector('.search-button').disabled);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('#op option').length === 3);
  await page.locator('#op').selectOption(JSON.stringify(['SYN-OP-20', '1']));
  await page.waitForFunction(() => !document.querySelector('.extract-button').disabled);
  await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
  await page.locator('.accordion-toggle').first().waitFor();
  // The current workspace visibly reports the safe disabled legacy-writeback outcome.
  await page.locator('.hospital-status[data-hospital-status="disabled"]').waitFor();
  assert.equal(await page.locator('.accordion-toggle').count(), 5);
  assert.equal(await page.locator('#op').inputValue(), JSON.stringify(['SYN-OP-20', '1']));
  const counters = await (await page.request.get(base + '/__test/counters')).json();
  assert.equal(counters.foundryCalls, 1); assert.deepEqual(errors, []);
  await page.screenshot({ path: path.join(evidence, 'supplied-procedure-policy.png'), fullPage: true });
  fs.writeFileSync(path.join(evidence, 'policy-checks.json'), JSON.stringify({ passed: true, synthetic: true, hospitalSaveBlocked: true, selectedNote: '1', counters }, null, 2));
} finally { await browser.close(); }
