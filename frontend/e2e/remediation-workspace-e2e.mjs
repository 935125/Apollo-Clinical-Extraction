// Isolated browser/UI regression. Synthetic route handlers are test-only; no backend or external service is contacted.
import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import http from 'node:http';
import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../dist/cx-review-ui/browser/', import.meta.url));
const server = http.createServer(async (req, res) => {
  try {
    let pathname = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
    let file = path.resolve(root, '.' + pathname);
    if (!file.startsWith(path.resolve(root) + path.sep) && file !== path.resolve(root)) { res.writeHead(403).end(); return; }
    if (!path.extname(pathname)) file = path.join(root, 'index.html');
    const bytes = await fs.readFile(file);
    res.setHeader('Content-Type', ({ '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png' })[path.extname(file)] || 'application/octet-stream');
    res.end(bytes);
  } catch { res.writeHead(404).end(); }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const base = `http://127.0.0.1:${server.address().port}`;
const browser = await chromium.launch({ headless: true });
try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  const errors = []; page.on('pageerror', error => errors.push(error.message));
  let expired = false, extractions = 0;
  const visit = { opNumber: 'OP-SYN-1', opNoteId: 'note-1', visitDate: '2026-12-01T10:00:00Z' };
  const source = { ...visit, uhid: 'SYN-1', recommendations: 'Review tomorrow.', sourceHash: 'synthetic-hash', sourceVersion: 'synthetic-v1' };
  const extraction = { extractionId: 'synthetic-run', correlationId: 'synthetic-run', schemaVersion: '1.0', saved: true,
    extractedAt: '2026-12-01T10:00:00Z', executionDurationMs: 1, inputType: 'op_recommendations',
    preprocessed: { charLength: 16, sections: [] }, medications: [], investigations: [], followUps: [], careAdvice: [], otherRecommendations: [],
    validationSummary: { hasErrors: false, errorCount: 0, warningCount: 1, audit: { quarantinedFacts: [{ entityType: 'followUp', candidateIndex: 0, field: 'instruction', reason: 'Synthetic unsupported instruction requires clinician review.' }] } },
    modelMetadata: { provider: 'foundry', finalExecutedProvider: 'MicrosoftFoundry', inferenceExecuted: true, sourceIdentity: source } };
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    const reply = (body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
    if (url.pathname.endsWith('/auth/me')) return reply({ id: 'synthetic-clinician', role: 'Doctor', displayName: 'Synthetic Test' });
    if (url.pathname.endsWith('/auth/csrf')) return route.fulfill({ contentType: 'application/json', headers: { 'Set-Cookie': 'XSRF-TOKEN=synthetic; Path=/' }, body: '{"token":"synthetic"}' });
    if (expired) return reply({ code: 'SESSION_EXPIRED' }, 401);
    if (url.pathname.endsWith('/encounters')) return reply({ uhid: source.uhid, visits: [visit] });
    if (url.pathname.endsWith('/recommendations')) return reply(source);
    if (url.pathname.endsWith('/extract')) { extractions++; return reply({ state: 'Partially Verified', extraction, exportAllowed: false }); }
    return reply({ code: 'TEST_UNEXPECTED_ROUTE' }, 404);
  });
  await page.goto(base);
  await page.locator('#op-search').fill(visit.opNumber);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.getByRole('button', { name: 'Extract Note', exact: true }).click();
  await page.locator('#medications-toggle').waitFor();
  assert.match(await page.locator('.extraction-status').innerText(), /Partially verified/);
  assert.match(await page.getByRole('alert').innerText(), /withheld or require review/i);
  assert.match(await page.locator('.results-panel').innerText(), /Synthetic unsupported instruction requires clinician review/);
  assert.match(await page.locator('.results-panel').innerText(), /No validated recommendations/);
  assert.equal(await page.locator('.export-button').count(), 0); // Baseline workspace exposes exports through APIs, without a download menu.
  assert.equal(extractions, 1);
  // A current-session 401 must remove all old clinical data from the actual rendered DOM.
  expired = true;
  await page.locator('#op-search').fill('OP-SYN-2');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.getByText('Your session has ended. Sign in again to continue.', { exact: true }).waitFor();
  assert.equal(await page.locator('.source-text').count(), 0);
  assert.equal(await page.locator('#medications-toggle').count(), 0);
  assert.equal(await page.locator('#op-search').inputValue(), '');
  assert.equal(await page.locator('.extract-button').isDisabled(), true);
  assert.deepEqual(errors, []);
  console.log('PASS: Chromium production bundle; partial review, empty results, export gating, session expiration and clinical DOM clearing. Synthetic routes only; no DB or Foundry verification.');
} finally {
  await browser.close();
  await new Promise(resolve => server.close(resolve));
}
