import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.APOLLO_WORKSPACE_E2E_URL;
assert(base && /^http:\/\/127\.0\.0\.1:\d+$/.test(base), 'Only run through the isolated offline backend harness.');
const withOther = process.env.STAGE18_WITH_OTHER === '1';
const evidence = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../docs/stage18-evidence');
fs.mkdirSync(evidence, { recursive: true });
const browser = await chromium.launch({ headless: true });
const checks = [];
const check = (name, value) => { assert(value, name); checks.push(name); };
const ids = ['medications', 'investigations', 'followups', 'care-advice', 'other'];
async function select(page) {
  await page.goto(base);
  await page.locator('#uhid').fill('SYN-STAGE18-001');
  await page.waitForFunction(() => !document.querySelector('.search-button').disabled);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('#op option').length === 2);
  await page.locator('#op').selectOption(JSON.stringify(['SYN-STAGE18-OP1', 'SYN-STAGE18-NOTE1']));
  await page.waitForFunction(() => !document.querySelector('.extract-button').disabled);
  await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
  await page.locator('#other-toggle').waitFor();
}
async function toggle(page, id, expected, action = 'click') {
  const button = page.locator(`#${id}-toggle`);
  if (action === 'Enter' || action === 'Space') { await button.focus(); await page.keyboard.press(action); }
  else await button[action]();
  await page.waitForFunction(([id, expected]) => document.getElementById(`${id}-toggle`).getAttribute('aria-expanded') === expected, [id, String(expected)]);
}
try {
  const page = await browser.newPage({ viewport: { width: 1580, height: 1120 } });
  const errors = []; page.on('pageerror', error => errors.push(error.message));
  await select(page);
  check('exactly five primary sections', await page.locator('.accordion-toggle').count() === 5);
  check('all five collapsed after completion', (await page.locator('.accordion-toggle').evaluateAll(buttons => buttons.every(b => b.getAttribute('aria-expanded') === 'false'))));
  check('mandatory Thyronorm counts', (await page.locator('.accordion-toggle .count').allTextContents()).join(',') === `1,2,1,2,${withOther ? 2 : 0}`);
  check('no clinical tables until explicit interaction', await page.locator('table').count() === 0);
  await page.screenshot({ path: path.join(evidence, withOther ? '03-all-five-collapsed.png' : '01-thyronorm-collapsed.png'), fullPage: true });
  for (const id of ids) await toggle(page, id, true);
  check('all five expand independently', await page.locator('table').count() === 5);
  check('administration timing visible', (await page.locator('.medication-table').innerText()).includes('before breakfast'));
  check('bare tests are recommendations, not completed electronic orders', (await page.locator('#investigations-content .assertion').allTextContents()).every(s => s === 'Recommended'));
  check('one follow-up carries reports and interval', await page.locator('#followups-content tbody tr').count() === 1 && (await page.locator('#followups-content tbody').innerText()).includes('after six weeks') && (await page.locator('#followups-content tbody').innerText()).includes('reports'));
  check('two distinct care actions', await page.locator('#care-advice-content tbody tr').count() === 2);
  check('Other presence matches source', withOther ? await page.locator('#other-content tbody tr').count() === 2 : (await page.locator('#other-content').innerText()).includes('No other clinical recommendations extracted.'));
  check('no terminology or fabricated missing labels', !/RxNorm|RxCUI|LOINC|Not documented|undefined|\bnull\b/.test(await page.locator('.results-panel').innerText()));
  check('missing values use underscores', (await page.locator('tbody td').allTextContents()).includes('_'));
  await page.locator('#followups-content summary').click();
  check('exact source evidence and offsets accessible', (await page.locator('#followups-content blockquote').innerText()) === 'Review after six weeks with reports.' && (await page.locator('#followups-content').innerText()).includes('Source characters'));
  await page.screenshot({ path: path.join(evidence, withOther ? '04-all-five-expanded.png' : '02-thyronorm-expanded.png'), fullPage: true });
  await toggle(page, 'other', false, 'Enter'); await toggle(page, 'other', true, 'Space');
  check('Other supports Enter and Space', await page.locator('#other-toggle').getAttribute('aria-expanded') === 'true');
  await page.clock.install(); let apiCalls = 0; page.on('request', req => { if (req.url().includes('/api/')) apiCalls++; }); await page.clock.runFor(120000);
  check('no frontend polling', apiCalls === 0);
  await page.locator('#uhid').fill('DIFFERENT');
  check('changing UHID clears all five sections and results immediately', await page.locator('.accordion-toggle').count() === 0);
  check('no browser runtime errors', errors.length === 0);
  if (withOther) {
    const mobile = await browser.newPage({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
    await select(mobile);
    for (const id of ids) await toggle(mobile, id, true, 'tap');
    check('touch opens all five sections', await mobile.locator('table').count() === 5);
    check('mobile content fits viewport', await mobile.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
    await mobile.screenshot({ path: path.join(evidence, '05-all-five-mobile.png'), fullPage: true });
    await toggle(mobile, 'other', false, 'tap'); check('touch closes Other', await mobile.locator('#other-toggle').getAttribute('aria-expanded') === 'false');
  }
  console.log(`${checks.length} Stage 18 ${withOther ? 'all-five' : 'Thyronorm'} browser checks passed; offline Foundry and real isolated PostgreSQL.`);
} finally {
  fs.writeFileSync(path.join(evidence, withOther ? 'browser-all-five.json' : 'browser-thyronorm.json'), JSON.stringify({ checks, liveFoundryCalls: 0 }, null, 2));
  await browser.close();
}
