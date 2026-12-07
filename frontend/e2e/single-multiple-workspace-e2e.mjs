// End-to-end Chromium verification of the Single / Multiple Note Workspace and
// live database-backed incoming recommendations queue (real ASP.NET Core + isolated
// PostgreSQL with DBA-proposed sp_list_opemrnotes_nlp + offline Foundry HTTP stub).
import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const base = process.env.APOLLO_WORKSPACE_E2E_URL;
const evidence = process.env.APOLLO_BROWSER_EVIDENCE;
assert(base && /^http:\/\/127\.0\.0\.1:\d+$/.test(base) && evidence, 'Run through the isolated synthetic backend harness.');
fs.mkdirSync(evidence, { recursive: true });

const browser = await chromium.launch({ headless: true });
const checks = [];
const errors = [];
const requests = [];
const check = (name, ok) => {
  assert(ok, name);
  checks.push({ name, passed: true });
};

try {
  const context = await browser.newContext({ viewport: { width: 1520, height: 1000 } });
  const page = await context.newPage();
  page.on('pageerror', err => errors.push(err.message));
  page.on('request', req => {
    if (req.url().includes('/api/')) {
      requests.push({ method: req.method(), path: new URL(req.url()).pathname, search: new URL(req.url()).search });
    }
  });

  // 1 & 2. Open '/' directly into Single Note with right-aligned Single | Multiple toggle
  await page.goto(base);
  await page.locator('#op-search').waitFor();
  check('Single Note route loaded at / with masked UHID', await page.locator('#uhid').isDisabled());
  const singleToggleBox = await page.locator('.mode-nav').boundingBox();
  check('Single | Multiple toggle is positioned on the right side in Single view', !!singleToggleBox && singleToggleBox.x > 1000);
  await page.locator('#op-search').fill('SYN-OP-20');
  await page.waitForFunction(() => !document.querySelector('.search-button')?.disabled);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('#op option').length === 3);
  await page.locator('#op').selectOption(JSON.stringify(['SYN-OP-20', '1']));
  await page.waitForFunction(() => !document.querySelector('.extract-button')?.disabled);
  check('Single Note loads note 1 without extracting', (await page.locator('.source-text').innerText()).length > 0);
  await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
  await page.locator('#medications-toggle').waitFor();
  check('Single Note extraction renders all 5 accordions', (await page.locator('.accordion-toggle').count()) === 5);

  // 3 & 4. Switch directly to Multiple Notes via the right-aligned header toggle
  await page.getByRole('button', { name: 'Multiple', exact: true }).click();
  await page.getByRole('heading', { name: 'Incoming Clinical Recommendations' }).waitFor();
  const multipleToggleBox = await page.locator('.mode-nav').boundingBox();
  check('Single | Multiple toggle stays anchored on the right side in Multiple view', !!multipleToggleBox && Math.abs(multipleToggleBox.x - singleToggleBox.x) <= 8);
  await page.locator('.db-status[data-status="Connected"]').waitFor();
  await page.locator('.queue-table tbody tr').first().waitFor();
  check('Last 1 hour preset is active by default', (await page.getByRole('button', { name: 'Last 1 hour', exact: true }).getAttribute('aria-pressed')) === 'true');
  check('Last 1 hour shows 2 recent multi-note rows (excluding 3h and 48h notes)', (await page.locator('.queue-table tbody tr').count()) === 2);
  check('UHID is masked in queue table', (await page.locator('.queue-table').innerText()).includes('••••••••'));
  check('Raw UHID is not leaked in queue table', !(await page.locator('.queue-table').innerText()).includes('SYN-UHID-20'));
  await page.screenshot({ path: path.join(evidence, '02-multiple-notes-1h.png'), fullPage: true });

  // Switch to Last 5 hours -> older 3-hour synthetic note appears
  await page.getByRole('button', { name: 'Last 5 hours', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('.queue-table tbody tr').length === 3);
  check('Last 5 hours expands queue to include 3h note', (await page.locator('.queue-table tbody tr').count()) === 3);

  // Return to Last 1 hour
  await page.getByRole('button', { name: 'Last 1 hour', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('.queue-table tbody tr').length === 2);

  // 7. Refresh triggers fresh backend call and updates last-refreshed
  const beforeRefresh = requests.filter(r => r.path.endsWith('/incoming-recommendations')).length;
  await page.getByRole('button', { name: 'Refresh', exact: true }).click();
  await page.waitForFunction(
    expected => document.querySelector('[data-testid="last-refreshed"]')?.textContent?.includes('Last refreshed:'),
    beforeRefresh
  );
  const afterRefresh = requests.filter(r => r.path.endsWith('/incoming-recommendations')).length;
  check('Refresh triggers a fresh backend database request', afterRefresh > beforeRefresh);

  // 8. Search for a synthetic record (second note sharing SYN-OP-20)
  await page.locator('#queue-search').fill('Review after one week');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.waitForFunction(() => document.querySelectorAll('.queue-table tbody tr').length === 1);
  check('Search narrows table to exact matching note 2', (await page.locator('.queue-table tbody tr').first().innerText()).includes('Note 2'));

  // 9 & 10. Click Open and verify exact note 2 is selected in Single Note workspace (NOT note 1!)
  await page.locator('.queue-table tbody tr').first().getByRole('button', { name: 'Open' }).click();
  await page.locator('.source-text').waitFor();
  const loadedText = await page.locator('.source-text').innerText();
  check('Open selects exact note 2 in Single Note workspace', loadedText.includes('Review after one week.'));
  check('Selected dropdown option matches exact [SYN-OP-20, 2] identity', (await page.locator('#op').inputValue()) === JSON.stringify(['SYN-OP-20', '2']));
  await page.screenshot({ path: path.join(evidence, '03-opened-exact-note.png'), fullPage: true });

  // Return to Multiple Notes preserving search/time-window state
  const returnResponse = page.waitForResponse(r => r.url().includes('/incoming-recommendations') && r.request().method() === 'GET');
  await page.getByRole('button', { name: /Back to Multiple Notes/ }).click();
  const returnUrl = (await returnResponse).url();
  await page.locator('.queue-table tbody tr').first().waitFor();
  const restoredSearch = await page.locator('#queue-search').inputValue();
  assert.equal(restoredSearch, 'Review after one week', `Expected preserved search, got '${restoredSearch}' | returnUrl=${returnUrl}`);
  check('Back to Multiple Notes preserves search state in memory', restoredSearch === 'Review after one week' && decodeURIComponent(returnUrl).includes('search=Review after one week'));
  check('No clinical data persisted in browser localStorage', await page.evaluate(() => localStorage.length === 0));

  // Verify queue retrieval did NOT invoke Foundry beyond the single explicit Single Note extraction
  const counters = await (await context.request.get(base + '/__test/counters')).json();
  check('Queue browsing and exact-note opening triggered zero extra Foundry calls', counters.foundryCalls === 1);
  check('No browser runtime errors', errors.length === 0);

  await context.close();

  // Quick responsive mobile check on mode selection and multiple notes
  const mobile = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  const mPage = await mobile.newPage();
  mPage.on('pageerror', err => errors.push(err.message));
  await mPage.goto(base);
  await mPage.getByRole('button', { name: 'Multiple', exact: true }).tap();
  await mPage.locator('.queue-table').waitFor();
  check('Mobile mode selection and queue have no page-level horizontal overflow', await mPage.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1));
  await mobile.close();

  fs.writeFileSync(path.join(evidence, 'single-multiple-e2e-results.json'), JSON.stringify({ passed: true, checks, errors, counters }, null, 2));
  console.log(`PASS: ${checks.length} Single/Multiple workspace E2E checks passed against real ASP.NET Core + isolated PostgreSQL.`);
} finally {
  await browser.close();
}
