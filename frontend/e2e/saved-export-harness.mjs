// Browser test driver for the current API-only export contract. No production download menu is injected.
import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createHash } from 'node:crypto';

export async function runSavedExportScenario(hospital, verifyFacts) {
  const base = process.env.APOLLO_WORKSPACE_E2E_URL, evidence = process.env.APOLLO_BROWSER_EVIDENCE;
  assert(base && /^http:\/\/127\.0\.0\.1:\d+$/.test(base) && evidence, 'Use the disposable synthetic backend harness.');
  fs.mkdirSync(evidence, { recursive: true });
  const browser = await chromium.launch({ headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 1580, height: 1040 }, acceptDownloads: true });
    const errors = [], checks = [], files = {}, requests = [];
    const check = (name, condition) => { assert(condition, name); checks.push(name); };
    page.on('pageerror', error => errors.push(error.message));
    page.on('request', request => { if (request.url().includes('/clinical-workspace/export?')) requests.push(request.method()); });
    await page.goto(base);
    check('current workspace has no export menu', await page.locator('.export-button').count() === 0);
    await page.locator('#op-search').fill(hospital ? 'SYN-OP-20' : 'SYN-STAGE19-OP1');
    await page.getByRole('button', { name: 'Search', exact: true }).click();
    if (hospital) {
      await page.waitForFunction(() => document.querySelectorAll('#op option').length === 3);
      await page.locator('#op').selectOption(JSON.stringify(['SYN-OP-20', '1']));
    }
    await page.waitForFunction(() => !document.querySelector('.extract-button').disabled);
    const response = page.waitForResponse(r => r.url().endsWith('/clinical-workspace/extract') && r.request().method() === 'POST');
    await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
    const result = await (await response).json();
    if (hospital) check('exact selected EHIS note is extracted', result.extraction.modelMetadata.sourceIdentity.opNoteId === '1');
    await page.locator('#other-toggle').waitFor();
    check('saved extraction is available for authorized export', result.extraction.saved && result.exportAllowed);
    check('six-item note has expected category counts', (await page.locator('.accordion-toggle .count').allTextContents()).join(',') === '1,1,0,3,1');
    check('five accordions remain collapsed', await page.locator('.accordion-toggle').evaluateAll(bs => bs.length === 5 && bs.every(b => b.getAttribute('aria-expanded') === 'false')));
    if (hospital) check('hospital commit is explicitly verified', result.hospitalSave?.committed === true && result.hospitalSave?.status === 'Saved');
    const before = await (await page.request.get(base + '/__test/counters')).json();
    let auditReference;
    async function download(format) {
      const identity = result.extraction.modelMetadata.sourceIdentity;
      const parameters = new URLSearchParams({ extractionId: result.extraction.extractionId, format });
      for (const field of ['uhid', 'opNumber', 'opNoteId', 'sourceHash', 'sourceVersion']) parameters.set(field, identity[field]);
      if (format === 'audit-json' && auditReference) {
        parameters.set('auditExportedAt', auditReference.timestamp); parameters.set('auditSha256', auditReference.hash);
      }
      const event = page.waitForEvent('download');
      const headers = await page.evaluate(async url => {
        const response = await fetch(url, { credentials: 'same-origin' });
        if (!response.ok) throw new Error(`Export returned ${response.status}`);
        const disposition = response.headers.get('content-disposition') || '';
        const filename = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1] || /filename="?([^";]+)/i.exec(disposition)?.[1];
        if (!filename) throw new Error('Missing export filename');
        const anchor = document.createElement('a'); const blobUrl = URL.createObjectURL(await response.blob());
        anchor.href = blobUrl; anchor.download = decodeURIComponent(filename); anchor.click(); setTimeout(() => URL.revokeObjectURL(blobUrl), 1000);
        return { timestamp: response.headers.get('X-Apollo-Audit-Exported-At'), hash: response.headers.get('X-Apollo-Audit-Sha256') };
      }, '/api/v1/emr/clinical-workspace/export?' + parameters);
      const artifact = await event;
      check(`${format} filename contains no clinical identifiers`, /^apollo-extraction-[0-9a-f-]+\.(?:json|audit\.json|fhir\.json|csv)$/.test(artifact.suggestedFilename()));
      const destination = path.join(evidence, artifact.suggestedFilename()); await artifact.saveAs(destination);
      const bytes = fs.readFileSync(destination);
      if (format === 'audit-json') check('full audit bytes match compact reference SHA-256', createHash('sha256').update(bytes).digest('hex') === auditReference.hash);
      if (format === 'json') auditReference = headers;
      files[format] = bytes.toString('utf8').replace(/^\uFEFF/, '');
    }
    for (const format of ['json', 'audit-json', 'fhir', 'csv']) await download(format);
    await verifyFacts({ page, files, check });
    await page.setViewportSize({ width: 390, height: 844 });
    check('current mobile workspace also has no obsolete export menu', await page.locator('.export-button').count() === 0);
    await page.screenshot({ path: path.join(evidence, 'current-mobile-workspace.png'), fullPage: true });
    await download('json');
    check('five browser downloads use only the GET export API', requests.length === 5 && requests.every(method => method === 'GET'));
    const after = await (await page.request.get(base + '/__test/counters')).json();
    check('exports execute no additional model inference', before.foundryCalls === 1 && after.foundryCalls === 1 && before.localCalls === 0 && after.localCalls === 0);
    await page.locator('#op-search').fill('DIFFERENT');
    check('changing OP clears displayed extraction', await page.locator('#medications-toggle').count() === 0);
    check('no browser runtime errors', errors.length === 0);
    fs.writeFileSync(path.join(evidence, 'browser-checks.json'), JSON.stringify({ synthetic: true, liveFoundryCalls: 0, checks }, null, 2));
    console.log(JSON.stringify({ passed: checks.length, checks }));
  } finally { await browser.close(); }
}
