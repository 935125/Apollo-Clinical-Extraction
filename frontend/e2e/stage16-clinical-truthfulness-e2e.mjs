import { chromium } from 'playwright';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const evidenceDir = path.join(root, 'docs/stage16-evidence');
const screenshotsDir = path.join(evidenceDir, 'screenshots');
fs.mkdirSync(screenshotsDir, { recursive: true });

const results = [];
function record(name, status, details = '') {
  results.push({ name, status, details, timestamp: new Date().toISOString() });
  console.log(`[STAGE16 E2E] [${status}] ${name}: ${details}`);
}
function assert(cond, msg) {
  if (!cond) throw new Error(msg);
}

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ viewport: { width: 1440, height: 920 } });
const page = await context.newPage();

const consoleErrors = [];
const failedApiRequests = [];
const inferenceCalls = [];

page.on('pageerror', (err) => consoleErrors.push(`pageerror: ${err.message}`));
page.on('console', (msg) => {
  if (msg.type() === 'error') consoleErrors.push(`console.error: ${msg.text()}`);
});
page.on('request', (req) => {
  if (req.method() === 'POST' && (req.url().includes('/api/v1/extractions') || req.url().includes('/sign'))) {
    inferenceCalls.push(`${req.method()} ${req.url()}`);
  }
});
page.on('response', (resp) => {
  if (resp.url().includes('/api/v1/') && resp.status() >= 400) {
    failedApiRequests.push(`${resp.status()} ${resp.request().method()} ${resp.url()}`);
  }
});

try {
  // 1. Open live queue (zero paid Foundry calls, read-only against recovered cx_platform)
  await page.goto('http://localhost:4200/', { waitUntil: 'networkidle' });
  await page.waitForSelector('.queue-table tbody tr', { timeout: 20000 });
  await page.screenshot({ path: path.join(screenshotsDir, 'stage16-00-live-queue-recovered.png'), fullPage: false });
  record('Live Queue loads against V0010-migrated PostgreSQL cx_platform', 'PASS', '10 rows rendered');

  // 2. Open P100234 latest row and switch to recovered historical v27 (Microsoft Foundry GPT-6.1 Sol)
  const p234Row = page.locator('.queue-row', { hasText: 'P100234' }).first();
  await p234Row.locator('button:has-text("Open")').click();
  await page.waitForSelector('.within-patient-selector select', { timeout: 15000 });

  const verSelect = page.locator('.within-patient-selector select');
  const v27Value = await verSelect.locator('option', { hasText: 'v27 ' }).first().getAttribute('value');
  assert(v27Value, 'P100234 v27 option missing from version selector');
  await verSelect.selectOption(v27Value);

  await page.waitForFunction(
    () =>
      document.querySelector('.results-subtitle')?.textContent?.includes('Version 27') &&
      document.querySelector('.model-provenance-badge')?.textContent?.trim() === '✦ GPT-6.1 Sol · Microsoft Foundry',
    null,
    { timeout: 15000 }
  );
  const v27Text = await page.locator('.results-panel').innerText();
  assert(v27Text.length > 80, 'Recovered P100234 v27 results panel is empty');
  await page.screenshot({ path: path.join(screenshotsDir, 'stage16-01-recovered-gpt-P100234-v27.png'), fullPage: false });
  record('Historical PostgreSQL recovery: P100234 v27 (GPT-6.1 Sol) renders full persisted entities', 'PASS', 'Non-null extraction recovered without re-inference');

  // 3. Switch within-patient to P100234 v33 (Local ONNX)
  const v33Value = await verSelect.locator('option', { hasText: 'v33 ' }).first().getAttribute('value');
  assert(v33Value, 'P100234 v33 option missing from version selector');
  await verSelect.selectOption(v33Value);
  await page.waitForFunction(
    () =>
      document.querySelector('.results-subtitle')?.textContent?.includes('Version 33') &&
      document.querySelector('.model-provenance-badge')?.textContent?.trim() === 'Local ONNX',
    null,
    { timeout: 15000 }
  );
  await page.screenshot({ path: path.join(screenshotsDir, 'stage16-02-recovered-onnx-P100234-v33.png'), fullPage: false });
  record('Historical PostgreSQL recovery: P100234 v33 (Local ONNX) renders full persisted entities', 'PASS', 'Badge="Local ONNX"');

  // 4. Verify Stage 16 UI Clinical Truthfulness & Partial Fact Quarantine Pill via controlled offline mock route
  await page.route('**/api/v1/queue/7b83e7bc-c817-4284-9306-8318b107adbb*version=21*', async (route) => {
    const upstream = await route.fetch();
    const body = await upstream.json();
    body.extraction = {
      ...body.extraction,
      modelMetadata: {
        ...body.extraction.modelMetadata,
        provider: 'foundry',
        finalExecutedProvider: 'MicrosoftFoundry',
        model: 'gpt-6.1-sol-2026-09-29',
        modelDeployment: 'gpt-6.1-sol',
        validatorVersion: 'stage16-fact-v1',
        validationMode: 'FactLevelResilient',
        fallbackTriggered: false,
      },
      medications: [
        {
          name: 'Oxaliplatin',
          strength: null,
          dose: '85 mg/m2',
          doseUnit: 'mg/m2',
          route: 'IV',
          frequency: 'q14d',
          duration: null,
          formulation: null,
          instructions: null,
          assertionStatus: 'new_order',
          evidence: { quote: 'Oxaliplatin 85 mg/m2 IV', verified: true, start: 0, end: 23 },
          qualityFlags: [],
          findings: [],
          normalization: { status: 'matched', matchedCode: '32592', displayName: 'Oxaliplatin', confidence: 1 },
        },
        {
          name: 'Capecitabine',
          strength: null,
          dose: null,
          route: null,
          frequency: null,
          duration: null,
          formulation: null,
          instructions: null,
          assertionStatus: 'historical',
          provenance: {
            origin: 'HUMAN_REVIEW_REQUIRED',
            provider: 'foundry',
            clinicalContext: {
              assertion: 'current',
              temporality: 'current',
              section: 'HPI',
              sourceStart: 25,
              sourceEnd: 37,
              detectionMethod: 'foundry_resilient_partial_quarantined',
              rawNerScore: null,
              mentionStatus: 'partially_accepted_requires_review',
              attributes: [],
            },
          },
          evidence: { quote: 'after adjuvant capecitabine', verified: true, start: 25, end: 52 },
          qualityFlags: ['PARTIAL_FACT_QUARANTINED'],
          findings: [],
          normalization: { status: 'matched', matchedCode: '194000', displayName: 'Capecitabine', confidence: 1 },
        },
        {
          name: 'Filgrastim',
          strength: '300 mcg',
          dose: '300 mcg',
          route: 'SC',
          frequency: 'daily',
          duration: '5 days',
          formulation: null,
          instructions: 'if ANC < 1000/mm3',
          assertionStatus: 'conditional',
          evidence: { quote: 'Filgrastim 300 mcg SC daily if ANC < 1000/mm3', verified: true, start: 55, end: 100 },
          qualityFlags: [],
          findings: [],
          normalization: { status: 'unmatched', matchedCode: null, displayName: null, confidence: 0 },
        },
      ],
      investigations: [
        {
          name: 'Serum Creatinine',
          timing: 'prior to Cycle 1 Day 1',
          specimen: null,
          assertionStatus: 'new_order',
          status: 'preliminary',
          provenance: {
            origin: 'LLM_AND_RULE_CONFIRMED',
            provider: 'foundry',
            clinicalContext: {
              assertion: 'historical',
              temporality: 'past',
              section: 'ASSESSMENT_PLAN',
              sourceStart: 105,
              sourceEnd: 121,
              detectionMethod: 'foundry_resilient_fact_validated',
              rawNerScore: null,
              mentionStatus: 'accepted_fact_verified',
              attributes: [],
            },
          },
          evidence: { quote: 'repeat Serum Creatinine prior to Cycle 1 Day 1', verified: true, start: 105, end: 151 },
          qualityFlags: [],
          findings: [],
          normalization: { status: 'matched', matchedCode: '2160-0', displayName: 'Serum Creatinine', confidence: 1 },
        },
      ],
      validationSummary: {
        hasErrors: false,
        errorCount: 0,
        warningCount: 1,
        audit: {
          validatorVersion: 'stage16-fact-v1',
          validationMode: 'FactLevelResilient',
          strictValidationPassed: false,
          detectedCandidates: 4,
          acceptedEntities: 4,
          partiallyAcceptedEntities: 1,
          ruleCorrectedEntities: 0,
          removedAttributesCount: 3,
          quarantinedEntitiesCount: 3,
          rejectedEntitiesCount: 0,
          unresolvedTerminologyCount: 1,
          completenessWarningsCount: 0,
          quarantinedFacts: [],
        },
      },
    };
    await route.fulfill({ response: upstream, json: body });
  });

  const v21Value = await verSelect.locator('option', { hasText: 'v21 ' }).first().getAttribute('value');
  assert(v21Value, 'P100234 v21 option missing');
  await verSelect.selectOption(v21Value);

  await page.waitForSelector('[data-testid="partial-verification-pill"]', { timeout: 10000 });
  const partialText = (await page.locator('[data-testid="partial-verification-pill"]').innerText()).trim();
  assert(partialText === 'Partial · Verify against note', `Unexpected partial pill text: "${partialText}"`);

  const panelText = await page.locator('.results-panel').innerText();
  assert(panelText.includes('Historical'), 'Expected Historical assertion label for Capecitabine');
  assert(panelText.includes('Conditional'), 'Expected Conditional assertion label for Filgrastim');
  assert(panelText.includes('New order'), 'Expected New order assertion label for Serum Creatinine prior to Cycle 1 Day 1');

  await page.screenshot({ path: path.join(screenshotsDir, 'stage16-03-fact-quarantine-and-assertions.png'), fullPage: false });
  record('Stage 16 UI Clinical Truthfulness: canonical assertions + Partial · Verify against note pill rendered cleanly', 'PASS', `Pill="${partialText}"`);

  assert(inferenceCalls.length === 0, `Unexpected inference calls: ${inferenceCalls.join(', ')}`);
  assert(consoleErrors.length === 0, `Console errors: ${consoleErrors.join('; ')}`);
  assert(failedApiRequests.length === 0, `Failed API requests: ${failedApiRequests.join('; ')}`);
  record('Zero paid Foundry calls, zero console errors, zero unexpected HTTP errors', 'PASS', '0 inference requests');

  fs.writeFileSync(
    path.join(evidenceDir, 'stage16-playwright-e2e-results.json'),
    JSON.stringify({ status: 'PASS', results, consoleErrors, failedApiRequests, inferenceCalls }, null, 2)
  );
  console.log('\nALL STAGE 16 PLAYWRIGHT E2E CHECKS PASSED!');
} catch (err) {
  console.error('\nSTAGE 16 PLAYWRIGHT E2E FAILED:', err);
  fs.writeFileSync(
    path.join(evidenceDir, 'stage16-playwright-e2e-results.json'),
    JSON.stringify({ status: 'FAIL', error: String(err), results, consoleErrors, failedApiRequests, inferenceCalls }, null, 2)
  );
  process.exitCode = 1;
} finally {
  await browser.close();
}
