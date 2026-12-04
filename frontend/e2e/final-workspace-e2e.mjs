import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const base = process.env.APOLLO_WORKSPACE_E2E_URL;
assert(base && /^http:\/\/127\.0\.0\.1:\d+$/.test(base), 'Run through the isolated backend browser test harness.');
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const evidence = process.env.APOLLO_BROWSER_EVIDENCE;
assert(evidence, 'The isolated harness must provide a fresh evidence directory.');
fs.mkdirSync(evidence, { recursive: true });
const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ viewport: { width: 1560, height: 1050 } });
const page = await context.newPage();
const errors = [], requests = [], failures = [], checks = [];
page.on('pageerror', error => errors.push(error.message));
page.on('request', request => { if (request.url().includes('/api/')) requests.push({ method: request.method(), url: new URL(request.url()).pathname }); });
page.on('response', async response => { if (response.url().includes('/api/') && response.status() >= 400) failures.push({ url: new URL(response.url()).pathname, status: response.status(), body: await response.text().catch(() => '') }); });
const check = (name, value) => { assert(value, name); checks.push({ name, passed: true }); };
async function expanded(locator, value) {
  await locator.page().waitForFunction(([id, expected]) => document.getElementById(id)?.getAttribute('aria-expanded') === expected,
    [await locator.getAttribute('id'), String(value)]);
  return true;
}
async function search(opNumber) {
  await page.locator('#op-search').fill(opNumber);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
}
async function source(op, id) {
  await page.locator('#op').selectOption(JSON.stringify([op, id]));
  await page.waitForFunction(() => !document.querySelector('.note-content')?.getAttribute('aria-busy')?.includes('true'));
}
try {
  await page.goto(base);
  check('UHID input is masked and disabled', await page.locator('#uhid').isDisabled());
  await page.locator('#op-search').fill('OP-10');
  await page.getByRole('button', { name: 'Search', exact: true }).waitFor({ state: 'visible' });
  await page.waitForFunction(() => !document.querySelector('.search-button').disabled);
  check('initial extraction disabled', await page.getByRole('button', { name: 'Extract Note', exact: true }).isDisabled());
  check('no patient directory or queue requested on load', !requests.some(r => r.url.endsWith('/patients') || r.url.endsWith('/encounters') || r.url.includes('/queue')));
  await page.screenshot({ path: path.join(evidence, '01-empty-desktop.png'), fullPage: true });
  await search('OP-10');
  await page.waitForFunction(() => document.querySelectorAll('#op option').length === 3);
  check('multiple visits and distinct notes preserved', (await page.locator('#op option').allTextContents()).filter(x => x.includes('OP-10')).length === 2);
  await source('OP-10', 'note-A');
  await page.getByText('Continue metformin 500 mg tablets', { exact: false }).waitFor();
  check('selection does not submit extraction', !requests.some(r => r.method === 'POST' && r.url.endsWith('/extract')));
  await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
  await page.waitForFunction(() => document.querySelector('#medications-toggle') || document.querySelector('[role="alert"]'));
  if (await page.getByRole('alert').count()) throw new Error(await page.getByRole('alert').innerText() + JSON.stringify(failures));
  await page.getByRole('button', { name: /Medications/ }).waitFor();
  check('completion is saved Foundry result', (await page.locator('.model-badge').innerText()).includes('gpt-6.1-sol-2026-09-29') && (await page.locator('.model-badge').innerText()).includes('Microsoft Foundry'));
  const meds = page.locator('#medications-toggle'), investigations = page.locator('#investigations-toggle');
  check('both accordions closed after extraction', await meds.getAttribute('aria-expanded') === 'false' && await investigations.getAttribute('aria-expanded') === 'false');
  check('collapsed clinical tables absent', await page.locator('table').count() === 0);
  await page.screenshot({ path: path.join(evidence, '02-collapsed-desktop.png'), fullPage: true });
  await meds.click(); await investigations.click();
  check('independent click toggles', await expanded(meds, true) && await expanded(investigations, true));
  check('medication seven clinical columns', (await page.locator('.medication-table thead th').allTextContents()).join('|') === 'Medication|Strength|Dose|Route|Frequency|Duration|Clinical Assertion');
  check('investigation four clinical columns', (await page.locator('#investigations-content thead th').allTextContents()).join('|') === 'Investigation|Order Intent|Timing|Result');
  check('missing values use underscore', (await page.locator('tbody td').allTextContents()).includes('_'));
  check('clinical assertion preserved', (await page.locator('table').allTextContents()).join(' ').includes('Allergy') && (await page.locator('table').allTextContents()).join(' ').includes('Discontinued'));
  const output = await page.locator('.results-panel').innerText();
  check('terminology and old missing-value labels absent', !/RxNorm|RxCUI|LOINC|Not resolved|Not documented|undefined|\bnull\b/i.test(output));
  check('evidence normalization fields never rendered in tooltips', !/RxNorm|LOINC|candidateCode|matchedCode/.test(await page.locator('.results-panel').innerHTML()));
  await page.screenshot({ path: path.join(evidence, '03-expanded-desktop.png'), fullPage: true });
  await meds.click(); await investigations.click(); await meds.focus(); await page.keyboard.press('Enter');
  check('Enter opens medication accordion', await expanded(meds, true));
  await page.keyboard.press('Space'); check('Space closes medication accordion', await expanded(meds, false));
  await investigations.focus(); await page.keyboard.press('Space'); check('Space opens investigation accordion', await expanded(investigations, true));
  await page.keyboard.press('Enter'); check('Enter closes investigation accordion', await expanded(investigations, false));
  await page.clock.install(); const before = requests.length; await page.clock.runFor(120_000);
  check('no background polling during two idle minutes', requests.length === before);
  const counters = await (await context.request.get(base + '/__test/counters')).json();
  check('one Foundry stub invocation and no ONNX', counters.foundryCalls === 1 && counters.localCalls === 0);
  await search('OP-20');
  await page.getByText('No clinical recommendations available for this OP visit.').waitFor();
  check('empty OP disables extraction and clears results', await page.getByRole('button', { name: 'Extract Note', exact: true }).isDisabled() && await page.locator('table').count() === 0 && await meds.count() === 0);
  await search('OP-10');
  await page.waitForFunction(() => document.querySelectorAll('#op option').length === 3);
  await source('OP-10', 'note-B'); await page.getByText('Order a CBC today.', { exact: true }).waitFor();
  check('switching notes loads exact recommendation', await page.locator('.source-text').innerText() === 'Order a CBC today.');
  await page.locator('#op-search').fill('INVALID');
  check('editing OP number immediately clears source', await page.locator('.source-text').count() === 0 && await page.locator('#op').count() === 0);
  await page.getByRole('button', { name: 'Search', exact: true }).click(); await page.getByRole('alert').waitFor();
  check('invalid OP has no stale OP options', await page.locator('#op').count() === 0);
  await context.close();

  const mobile = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  const touch = await mobile.newPage(); await touch.goto(base); await touch.locator('#op-search').fill('OP-10');
  await touch.waitForFunction(() => !document.querySelector('.search-button').disabled);
  await touch.getByRole('button', { name: 'Search', exact: true }).tap(); await touch.waitForFunction(() => document.querySelectorAll('#op option').length === 3);
  await touch.locator('#op').selectOption(JSON.stringify(['OP-10', 'note-A'])); await touch.getByRole('button', { name: 'Extract Note', exact: true }).waitFor();
  await touch.waitForFunction(() => !document.querySelector('.extract-button').disabled); await touch.getByRole('button', { name: 'Extract Note', exact: true }).tap();
  await touch.locator('#medications-toggle').waitFor();
  await touch.screenshot({ path: path.join(evidence, '04-collapsed-mobile.png'), fullPage: true });
  await touch.locator('#medications-toggle').tap(); await touch.locator('#investigations-toggle').tap();
  check('touch opens both independent accordions', await expanded(touch.locator('#medications-toggle'), true) && await expanded(touch.locator('#investigations-toggle'), true));
  check('mobile page fits viewport', await touch.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
  check('mobile medication attributes scroll without clipping', await touch.locator('.table-scroll').first().evaluate(e => e.scrollWidth > e.clientWidth && getComputedStyle(e).overflowX === 'auto'));
  await touch.screenshot({ path: path.join(evidence, '05-expanded-mobile.png'), fullPage: true });
  await touch.locator('#medications-toggle').tap(); check('touch closes medication accordion', await expanded(touch.locator('#medications-toggle'), false));
  await mobile.close(); check('no browser runtime errors', errors.length === 0);
  console.log(`${checks.length} browser checks passed; real ASP.NET Core + isolated PostgreSQL + offline Foundry HTTP fixture.`);
} finally {
  if (!page.isClosed()) await page.screenshot({ path: path.join(evidence, 'last-browser-state.png'), fullPage: true }).catch(() => {});
  fs.writeFileSync(path.join(evidence, 'playwright-results.json'), JSON.stringify({ checks, errors, failures, apiRequestCount: requests.length, liveFoundryCalls: 0 }, null, 2));
  await browser.close();
}
