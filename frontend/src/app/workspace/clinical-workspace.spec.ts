import { beforeEach, afterEach, describe, expect, it, vi } from 'vitest';
import { TestBed, ComponentFixture } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController } from '@angular/common/http/testing';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ClinicalWorkspace } from './clinical-workspace';
import { RecommendationSnapshot } from './workspace-api';
import { ClinicalExtractionResponse } from '../models/extraction.model';
import { EmrApi } from '../emr/emr-api';

const base = '/api/v1/emr/clinical-workspace';
const op = { opNumber: 'OP-SYN-10', opNoteId: 'note-A', visitDate: '2026-11-30T10:00:00Z' };
const op2 = { ...op, opNoteId: 'note-B' };
const source: RecommendationSnapshot = { ...op, uhid: 'SYN-100', recommendations: 'Continue metformin 500 mg.\nOrder CBC today.', sourceHash: 'verified-hash', sourceVersion: 'content-v1' };
const result: ClinicalExtractionResponse = {
  extractionId: 'run-1', correlationId: 'run-1', schemaVersion: '1.0', extractedAt: '2026-12-01', executionDurationMs: 80,
  inputType: 'op_recommendations', saved: true, preprocessed: { charLength: 50, sections: [] }, validationSummary: { hasErrors: false, errorCount: 0, warningCount: 0 },
  modelMetadata: { adapterType: 'microsoft_foundry', provider: 'foundry', finalExecutedProvider: 'MicrosoftFoundry', inferenceExecuted: true,
    model: 'gpt-6.1-sol-actual', modelDeployment: 'deployment-from-server', promptVersion: 'v4', sourceIdentity: source },
  medications: [{ name: 'metformin', strength: '500 mg', dose: null, route: null, frequency: null, duration: null, formulation: null, instructions: null,
    assertionStatus: 'historical', evidence: { quote: 'metformin', start: 9, end: 18, verified: true }, findings: [], qualityFlags: [],
    normalization: { status: 'matched', matchedCode: 'RX-SECRET-123', displayName: 'metformin', confidence: 1 } }],
  investigations: [{ name: 'CBC', timing: 'today', resultValue: null, specimen: null, assertionStatus: 'planned',
    evidence: { quote: 'CBC', start: 0, end: 3, verified: true }, findings: [], qualityFlags: [],
    normalization: { status: 'matched', matchedCode: 'LOINC-SECRET-234', displayName: 'CBC', confidence: 1 } }],
};
describe('Clinical extraction workspace', () => {
  let http: HttpTestingController, fixture: ComponentFixture<ClinicalWorkspace>, component: ClinicalWorkspace;
  beforeEach(async () => {
    TestBed.configureTestingModule({ imports: [ClinicalWorkspace], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController); fixture = TestBed.createComponent(ClinicalWorkspace); component = fixture.componentInstance;
    fixture.detectChanges(); http.expectOne('/api/v1/emr/auth/me').flush({ id: 'doc', role: 'Doctor' });
    http.expectOne('/api/v1/emr/auth/csrf').flush({ token: 'synthetic' }); fixture.detectChanges();
  });
  afterEach(() => { fixture.destroy(); http.verify(); });
  function select() {
    component.changeUhid('SYN-100'); component.search();
    http.expectOne(r => r.url === base + '/patients' && r.params.get('uhid') === 'SYN-100').flush({ uhid: 'SYN-100', visits: [op, op2] });
    component.selectOp(component.key(op));
    http.expectOne(r => r.url === base + '/recommendations' && r.params.get('opNoteId') === 'note-A').flush(source);
    fixture.detectChanges();
  }
  function complete() {
    select(); component.extract();
    const request = http.expectOne(base + '/extract');
    expect(request.request.body.recommendations).toBeUndefined(); expect(request.request.body.sourceHash).toBe(source.sourceHash);
    request.flush({ state: 'Completed', extractionId: 'run-1', extraction: result, jsonSaveSupported: true }); fixture.detectChanges();
  }
  it('starts empty with extraction disabled, no accordions expanded and no directory request', () => {
    expect(component.canExtract()).toBe(false); expect(component.medicationsOpen()).toBe(false); expect(component.investigationsOpen()).toBe(false);
    expect(fixture.nativeElement.textContent).toContain('Select an OP number to view clinical recommendations.');
    http.expectNone(r => r.url.startsWith(base));
  });
  it('searches only on submit and loads the exact note without extracting', () => {
    component.changeUhid('SYN-100'); http.expectNone(r => r.url.startsWith(base)); select();
    expect(component.source()?.recommendations).toBe(source.recommendations); expect(component.canExtract()).toBe(true);
    expect(fixture.nativeElement.querySelectorAll('#op option')).toHaveLength(3);
    expect(fixture.nativeElement.textContent).toContain('Note note-A'); http.expectNone(base + '/extract');
  });
  it.each([404, 403])('clears patient and source after invalid or unauthorized search (%i)', status => {
    complete(); component.changeUhid('INVALID'); component.search();
    http.expectOne(r => r.url === base + '/patients').flush({ detail: 'Patient not found or access is not authorized.' }, { status, statusText: 'denied' });
    expect(component.patient()).toBeNull(); expect(component.source()).toBeNull(); expect(component.extraction()).toBeNull(); expect(component.canExtract()).toBe(false);
  });
  it('supports authorized patient with no OP visits', () => {
    component.changeUhid('EMPTY'); component.search();
    http.expectOne(r => r.url === base + '/patients').flush({ uhid: 'EMPTY', visits: [] });
    expect(component.message()).toContain('No OP visits'); expect(component.canExtract()).toBe(false);
  });
  it('cancels obsolete patient and source HTTP requests', () => {
    component.changeUhid('FIRST'); component.search(); const pending = http.expectOne(r => r.url === base + '/patients');
    component.changeUhid('SECOND'); expect(pending.cancelled).toBe(true); expect(component.patient()).toBeNull();
    select(); component.selectOp(component.key(op2)); const note = http.expectOne(r => r.url === base + '/recommendations');
    component.changeUhid('THIRD'); expect(note.cancelled).toBe(true); expect(component.source()).toBeNull();
  });
  it('rejects mismatched source identities and missing recommendations', () => {
    select(); component.selectOp(component.key(op2)); http.expectOne(r => r.url === base + '/recommendations').flush(source);
    expect(component.source()).toBeNull(); expect(component.canExtract()).toBe(false);
    component.selectOp(component.key(op2)); http.expectOne(r => r.url === base + '/recommendations').flush({ ...source, ...op2, recommendations: ' ' });
    fixture.detectChanges(); expect(component.canExtract()).toBe(false); expect(fixture.nativeElement.textContent).toContain('No clinical recommendations available');
  });
  it('submits only once on explicit click and waits for saved results', () => {
    select(); component.extract(); component.extract(); const request = http.expectOne(base + '/extract');
    expect(component.status()).toBe('Submitting'); expect(component.extraction()).toBeNull(); expect(component.canExtract()).toBe(false);
    request.flush({ state: 'Processing', extractionId: 'run-1', extraction: null }); fixture.detectChanges();
    expect(component.status()).toBe('Processing'); expect(component.extraction()).toBeNull(); http.expectNone(r => r.url === base + '/result');
    component.checkStatus(); http.expectOne(r => r.url === base + '/result').flush({ state: 'Completed', extractionId: 'run-1', extraction: result });
    expect(component.extraction()).toEqual(result); expect(component.canExtract()).toBe(false);
  });
  it('keeps both accordions collapsed after completion and toggles them independently', () => {
    complete(); const med: HTMLButtonElement = fixture.nativeElement.querySelector('#medications-toggle'); const inv: HTMLButtonElement = fixture.nativeElement.querySelector('#investigations-toggle');
    expect(med.getAttribute('aria-expanded')).toBe('false'); expect(inv.getAttribute('aria-expanded')).toBe('false');
    expect(fixture.nativeElement.querySelectorAll('table')).toHaveLength(0);
    med.click(); fixture.detectChanges(); expect(med.getAttribute('aria-expanded')).toBe('true');
    inv.click(); fixture.detectChanges(); expect(inv.getAttribute('aria-expanded')).toBe('true'); expect(component.medicationsOpen()).toBe(true);
    med.click(); inv.click(); fixture.detectChanges(); expect(fixture.nativeElement.querySelectorAll('table')).toHaveLength(0);
  });
  it('renders exact clinical columns and underscore placeholders while keeping terminology out of the DOM', () => {
    complete(); component.medicationsOpen.set(true); component.investigationsOpen.set(true); fixture.detectChanges();
    const tables: HTMLTableElement[] = [...fixture.nativeElement.querySelectorAll('table')];
    expect([...tables[0].querySelectorAll('thead th')].map(x => x.textContent)).toEqual(['Medication', 'Strength', 'Dose', 'Route', 'Frequency', 'Duration', 'Clinical Assertion']);
    expect([...tables[1].querySelectorAll('thead th')].map(x => x.textContent)).toEqual(['Investigation', 'Order Intent', 'Timing', 'Result']);
    const text = fixture.nativeElement.textContent;
    for (const forbidden of ['RX-SECRET', 'LOINC-SECRET', 'RxNorm', 'LOINC', 'Not documented', 'Not resolved']) expect(text).not.toContain(forbidden);
    expect(text).toContain('Historical'); expect(text).toContain('Planned'); expect(text).toContain('gpt-6.1-sol-actual · Microsoft Foundry');
    expect(tables[0].querySelectorAll('tbody td')[1].textContent).toBe('_'); expect(result.medications[0].dose).toBeNull();
  });
  it.each(['patient', 'op', 'extraction'])('resets accordion and result state when changing %s', action => {
    complete(); component.medicationsOpen.set(true); component.investigationsOpen.set(true);
    if (action === 'patient') component.changeUhid('SYN-200');
    if (action === 'op') { component.selectOp(component.key(op2)); http.expectOne(r => r.url === base + '/recommendations').flush({ ...source, ...op2 }); }
    if (action === 'extraction') { component.selectOp(component.key(op)); http.expectOne(r => r.url === base + '/recommendations').flush(source); component.extract(); http.expectOne(base + '/extract').flush({ state: 'Queued', extraction: null }); }
    expect(component.medicationsOpen()).toBe(false); expect(component.investigationsOpen()).toBe(false); expect(component.extraction()).toBeNull();
  });
  it('shows safe Foundry failure and never resubmits during explicit recovery', () => {
    select(); component.extract(); http.expectOne(base + '/extract').flush({ detail: 'Microsoft Foundry could not complete.' }, { status: 503, statusText: 'unavailable' });
    expect(component.status()).toBe('Failed'); expect(component.extraction()).toBeNull(); component.extract(); http.expectNone(base + '/extract');
    component.checkStatus(); http.expectOne(r => r.url === base + '/result').flush({ state: 'NotCompleted', extraction: null });
    expect(component.status()).toBe('Result not yet available');
  });
  it('rejects extraction from another OP and never invents configured model provenance', () => {
    select(); expect(component.provenance()).toBe(''); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extraction: { ...result, modelMetadata: { ...result.modelMetadata, sourceIdentity: { ...source, opNumber: 'WRONG' } } } });
    expect(component.extraction()).toBeNull(); expect(component.status()).toBe('Failed');
  });
  it('retries a known service failure with the same selected source and preserves a saved result', () => {
    select(); component.extract();
    http.expectOne(base + '/extract').flush({ code: 'EXTRACTION_CAPACITY_EXCEEDED', detail: 'Service busy. Retry later.' }, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges(); expect(fixture.nativeElement.textContent).toContain('Retry with Microsoft Foundry');
    component.extraction.set(result);
    component.retryExtraction();
    const retry = http.expectOne(base + '/extract');
    expect(retry.request.body).toEqual({ uhid: source.uhid, opNumber: source.opNumber, opNoteId: source.opNoteId, sourceHash: source.sourceHash, sourceVersion: source.sourceVersion });
    retry.flush({ code: 'STORAGE_UNAVAILABLE', detail: 'Storage unavailable.' }, { status: 503, statusText: 'Unavailable' });
    expect(component.extraction()).toEqual(result);
  });
  it.each(['AZURE_TIMEOUT', 'AZURE_UNREACHABLE'])('offers status recovery for uncertain %s without another extraction', code => {
    select(); component.extract(); http.expectOne(base + '/extract').flush({ code, detail: 'Provider outcome needs review.' }, { status: 503, statusText: 'Unavailable' });
    expect(component.retryAvailable()).toBe(false); component.retryExtraction(); http.expectNone(base + '/extract');
  });
  it('cleans up subscriptions on navigation', () => {
    component.changeUhid('PENDING'); component.search(); const request = http.expectOne(r => r.url === base + '/patients'); fixture.destroy(); expect(request.cancelled).toBe(true);
  });
  it('preserves partial results but visibly requires clinical review with accordions closed', () => {
    select(); component.extract(); http.expectOne(base + '/extract').flush({ state: 'Partially Verified', extraction: result }); fixture.detectChanges();
    expect(component.verificationState()).toBe('Partially Verified');
    expect(component.status()).toContain('Partially verified');
    expect(fixture.nativeElement.querySelector('.results-panel').textContent).toContain('Some recommendations or attributes were withheld');
    expect(component.extraction()).toEqual(result);
    expect(component.medicationsOpen()).toBe(false); expect(component.investigationsOpen()).toBe(false);
  });
  it('clears all patient state and cancels outstanding requests on session invalidation', () => {
    complete(); component.checkStatus(); const pending = http.expectOne(r => r.url === base + '/result');
    TestBed.inject(EmrApi).invalidateSession(); fixture.detectChanges();
    expect(pending.cancelled).toBe(true); expect(component.patient()).toBeNull(); expect(component.source()).toBeNull();
    expect(component.extraction()).toBeNull(); expect(component.query()).toBe(''); expect(component.opQuery()).toBe('');
    expect(component.selectedKey()).toBe(''); expect(component.ready()).toBe(false); expect(component.canExport()).toBe(false);
    expect(fixture.nativeElement.textContent).not.toContain(source.recommendations);
  });
  it('clears clinical data when the active request returns an expired-session response', () => {
    complete(); component.checkStatus(); http.expectOne(r => r.url === base + '/result').flush({}, { status: 401, statusText: 'expired' });
    expect(component.source()).toBeNull(); expect(component.extraction()).toBeNull(); expect(component.ready()).toBe(false);
  });
  it('shows withheld field reasons and distinguishes empty from failed validation', () => {
    select(); component.extract();
    const partial = { ...result, medications: [{ ...result.medications[0], findings: [{ code: 'SOURCE_GROUNDING', severity: 'warning', field: 'dose', message: 'Dose was withheld because it was not supported by this medication clause.' }] }] };
    http.expectOne(base + '/extract').flush({ state: 'Partially Verified', extraction: partial }); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Dose was withheld');
    component.changeOpNumber('OP-SYN-10'); select(); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extraction: { ...result, medications: [], investigations: [] } }); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No validated recommendations were extracted.');
    component.changeOpNumber('OP-SYN-10'); select(); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extraction: { ...result, validationSummary: { hasErrors: true } } });
    expect(component.extraction()).toBeNull(); expect(component.status()).toBe('Failed'); expect(component.exportAllowed()).toBe(false);
  });
  it('invalidates a changed source and prevents extracting its old snapshot', () => {
    select(); component.extract(); http.expectOne(base + '/extract').flush({ code: 'SOURCE_CHANGED', detail: 'Recommendations have changed.' }, { status: 409, statusText: 'Conflict' });
    expect(component.source()).toBeNull(); expect(component.canExtract()).toBe(false); expect(component.extraction()).toBeNull();
  });
  it('shows a preflight authorization block without pretending that an extraction job exists', () => {
    select(); component.extract(); http.expectOne(base + '/extract').flush({ code: 'CLOUD_PROCESSING_NOT_APPROVED', detail: 'Institutional authorization is required.' }, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(component.status()).toBe('Blocked'); expect(component.submitted()).toBe(false); expect(component.canExtract()).toBe(true);
    expect(fixture.nativeElement.textContent).not.toContain('Check extraction status');
    component.checkStatus(); http.expectNone(r => r.url === base + '/result');
  });
  function completeStage18(otherEmpty = false) {
    select(); component.extract();
    const fields = { instruction: 'Review after six weeks with reports.', condition: null, evidence: {quote: 'Review after six weeks with reports.',start: 0,end: 36,verified: true}, verificationStatus: 'Verified', assertionStatus: 'recommended', reviewReasons: [], additionalEvidence: [] };
    http.expectOne(base + '/extract').flush({ state: 'Completed', extraction: { ...result, schemaVersion: '2.0.0',
      medications: [{ ...result.medications[0], instructions: 'before breakfast' }],
      followUps: [{ ...fields, timing: 'after six weeks', reason: null, specialty: null, conditional: false, documentsToBring: ['reports'] }],
      careAdvice: [{ ...fields, instruction: 'Regular walking', category: 'walking', frequency: null, duration: null, goal: null },{ ...fields, instruction: 'weight management', category: 'weight_management', frequency: null, duration: null, goal: null }],
      otherRecommendations: otherEmpty ? [] : [{ ...fields, instruction: 'Provide a medical certificate.', subcategory: 'supporting_documents', timing: null }],
      recommendationCoverage: { version: 'v1', complete: true, detectedActions: 6, representedActions: 6, requiresReviewCount: 0, items: [], rejectedCandidates: [] },
    } }); fixture.detectChanges();
  }
  it('renders exactly five independent accordions, all initially collapsed after a Stage 18 result', () => {
    completeStage18();
    const buttons: HTMLButtonElement[] = [...fixture.nativeElement.querySelectorAll('.accordion-toggle')];
    expect(buttons).toHaveLength(5); expect(buttons.every(b => b.getAttribute('aria-expanded') === 'false')).toBe(true);
    expect(fixture.nativeElement.querySelectorAll('table')).toHaveLength(0);
    for (const button of buttons.slice(2)) button.click(); fixture.detectChanges();
    expect(component.followUpsOpen()).toBe(true); expect(component.careAdviceOpen()).toBe(true); expect(component.otherOpen()).toBe(true);
    expect(fixture.nativeElement.querySelectorAll('#followups-content tbody tr')).toHaveLength(1);
    expect(fixture.nativeElement.querySelectorAll('#care-advice-content tbody tr')).toHaveLength(2);
    expect(fixture.nativeElement.textContent).toContain('Provide a medical certificate.');
    expect(fixture.nativeElement.textContent).not.toMatch(/RX-SECRET|LOINC-SECRET|Not documented|undefined|Source evidence|Source characters|Partially Verified|Source-grounded|\bVerified\b/);
    expect(fixture.nativeElement.querySelectorAll('.results-panel details, .results-panel blockquote')).toHaveLength(0);
    buttons[0].click(); fixture.detectChanges(); expect(fixture.nativeElement.textContent).toContain('Administration: before breakfast');
    expect(fixture.nativeElement.querySelector('#other-content td:nth-child(3)').textContent).toBe('_');
    buttons[4].click(); fixture.detectChanges(); expect(component.otherOpen()).toBe(false);
  });
  it('distinguishes a genuinely empty Other category from unsupported archived extraction data', () => {
    completeStage18(true); component.otherOpen.set(true); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#other-toggle .count').textContent).toBe('0');
    expect(fixture.nativeElement.textContent).toContain('No other clinical recommendations extracted.');
    component.extraction.set(result); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#other-toggle .count').textContent).toBe('_');
    expect(fixture.nativeElement.textContent).toContain('This archived extraction predates Other recommendation extraction.');
  });
  it.each(['uhid', 'op', 'extraction'])('closes all five accordions when changing %s', action => {
    completeStage18(); component.medicationsOpen.set(true); component.investigationsOpen.set(true); component.followUpsOpen.set(true); component.careAdviceOpen.set(true); component.otherOpen.set(true);
    if (action === 'uhid') component.changeUhid('DIFFERENT');
    else { component.selectOp(component.key(op2)); http.expectOne(r => r.url === base + '/recommendations').flush({ ...source, ...op2 });
      if (action === 'extraction') { component.extract(); http.expectOne(base + '/extract').flush({ state: 'Processing', extraction: null }); } }
    expect([component.medicationsOpen(),component.investigationsOpen(),component.followUpsOpen(),component.careAdviceOpen(),component.otherOpen()]).toEqual([false,false,false,false,false]);
  });
  it('makes missing source instructions visible for review without inventing an Other extraction or showing evidence quotes/offsets', () => {
    completeStage18(true);
    component.extraction.update(r => r && ({ ...r, recommendationCoverage: { version: 'v1', complete: false, detectedActions: 1, representedActions: 0, requiresReviewCount: 1, rejectedCandidates: [], items: [{ evidence: { quote: 'Arrange specialist consultation.', verified: true, start: 10, end: 42 }, category: 'otherRecommendations', disposition: 'requires_review', reason: 'Source instruction not represented.' }] } }));
    component.otherOpen.set(true); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Additional instructions for clinical review');
    expect(fixture.nativeElement.textContent).toContain('Arrange specialist consultation.');
    expect(fixture.nativeElement.querySelectorAll('.results-panel details, .results-panel blockquote')).toHaveLength(0);
    expect(fixture.nativeElement.querySelector('.results-panel').textContent).not.toMatch(/Source characters|Source evidence|not fully represented|Partially Verified|Source-grounded|\bVerified\b/);
    expect(fixture.nativeElement.querySelector('#other-toggle .count').textContent).toBe('0');
  });
  it('does not render the browser Extract download UI element and disables exports until server permission is granted', () => {
    expect(fixture.nativeElement.querySelector('.export-button')).toBeNull();
    complete(); expect(component.canExport()).toBe(false); component.download('json'); http.expectNone(r => r.url === base + '/export');
    component.exportAllowed.set(true); fixture.detectChanges(); expect(component.canExport()).toBe(true);
    expect(fixture.nativeElement.querySelector('.export-button')).toBeNull();
  });
  it('keeps JSON download compatible with a backend that does not advertise save-json', () => {
    complete(); component.exportAllowed.set(true); component.download('json');
    const pending = http.expectOne(r => r.url === base + '/export' && r.params.get('format') === 'json');
    pending.flush(null, { status: 503, statusText: 'Unavailable' });
    http.expectNone(r => r.url.includes('/save-json'));
  });
  it('carries the compact audit anchor to the full audit and clears it after a source change', () => {
    complete(); component.exportAllowed.set(true);
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:test') });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    component.download('json');
    http.expectOne(r => r.url === base + '/export').flush(new Blob(['compact']), { headers: {
      'X-Apollo-Audit-Exported-At': '2026-12-01T10:00:00Z', 'X-Apollo-Audit-Sha256': 'a'.repeat(64),
    } });
    component.download('audit-json');
    const audit = http.expectOne(r => r.url === base + '/export');
    expect(audit.request.params.get('auditSha256')).toBe('a'.repeat(64));
    expect(audit.request.params.get('auditExportedAt')).toBe('2026-12-01T10:00:00Z');
    audit.flush(new Blob(['audit']));
    component.changeUhid('DIFFERENT'); complete(); component.exportAllowed.set(true); component.download('audit-json');
    const fresh = http.expectOne(r => r.url === base + '/export');
    expect(fresh.request.params.has('auditSha256')).toBe(false); fresh.flush(new Blob(['fresh audit']));
    click.mockRestore();
  });
  it.each(['json', 'audit-json', 'fhir', 'csv'] as const)('downloads %s from the backend with identity, prevents duplicate clicks and revokes object URLs', format => {
    complete(); component.exportAllowed.set(true);
    const create = vi.fn(() => 'blob:test'), revoke = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: create });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revoke });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    component.download(format); component.download(format);
    const request = http.expectOne(r => r.url === base + '/export');
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('format')).toBe(format);
    expect(request.request.params.get('sourceHash')).toBe(source.sourceHash);
    expect(request.request.params.get('extractionId')).toBe('run-1');
    expect(component.exportLoading()).toBe(true);
    request.flush(new Blob(['synthetic export']));
    expect(click).toHaveBeenCalledOnce(); expect(create).toHaveBeenCalledOnce(); expect(revoke).toHaveBeenCalledWith('blob:test');
    expect(component.exportLoading()).toBe(false); expect(component.exportMessage()).toContain('download ready');
    http.expectNone(base + '/extract'); click.mockRestore();
  });
  it('cancels downloads and clears permission when changing patient', () => {
    complete(); component.exportAllowed.set(true); component.download('json'); const request = http.expectOne(r => r.url === base + '/export');
    component.changeUhid('DIFFERENT'); expect(request.cancelled).toBe(true); expect(component.canExport()).toBe(false); expect(component.exportLoading()).toBe(false);
  });
  it('shows safe failure feedback without resubmitting extraction', async () => {
    complete(); component.exportAllowed.set(true); component.download('csv');
    http.expectOne(r => r.url === base + '/export').flush(null, { status: 503, statusText: 'Unavailable' });
    await Promise.resolve(); await Promise.resolve(); expect(component.exportLoading()).toBe(false); expect(component.exportMessage()).toContain('could not be prepared');
    http.expectNone(base + '/extract');
  });
  it.each(['Saved','AlreadySaved','Disabled','SaveConflict','DatabaseUnavailable','ReviewRequired','Unauthorized','InvalidExtraction'])('shows the %s receipt at extraction completion', status => {
    select(); component.extract();
    const detail = 'Hospital receipt ' + status;
    const committed = status === 'Saved' || status === 'AlreadySaved';
    http.expectOne(base + '/extract').flush({ state: 'Completed', extractionId: 'run-1', extraction: result,
      hospitalSave: { status, committed, detail, extractionId: result.extractionId } });
    fixture.detectChanges();
    const statusEl = fixture.nativeElement.querySelector('.hospital-status');
    const expectedAttr = committed ? 'saved' : status === 'Disabled' ? 'disabled' : 'failed';
    expect(component.hospitalStatus()).toBe(expectedAttr);
    expect(component.hospitalMessage()).toContain(detail);
    expect(statusEl.textContent).toContain(detail);
    expect(statusEl.getAttribute('data-hospital-status')).toBe(expectedAttr);
    expect(component.extraction()).not.toBeNull();
    expect(component.exportMessage()).toBe('');
    http.expectNone(r => r.url.includes('/save-json'));
  });
  it('shows the approved source-policy block without discarding the selected extraction', () => {
    select(); component.extract();
    const detail = 'The supplied update procedure affects all rows for this OP number. Writeback is blocked because the source policy requires approval; matching rows contain different messages.';
    http.expectOne(base + '/extract').flush({ state: 'Completed', extractionId: 'run-1', extraction: result,
      hospitalSave: { status: 'ReviewRequired', committed: false, detail, extractionId: result.extractionId } });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.hospital-status').textContent).toContain('source policy requires approval');
    expect(component.extraction()?.modelMetadata.sourceIdentity?.opNoteId).toBe(source.opNoteId);
    expect(component.source()?.sourceHash).toBe(source.sourceHash);
  });
  it('labels a reused extraction as a previously saved result', () => {
    select(); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extractionId: 'run-1', extraction: {
      ...result, modelMetadata: { ...result.modelMetadata, reusedPersistedResult: true }
    }});
    fixture.detectChanges(); expect(component.provenance()).toContain('Previously saved result');
  });
  it('marks hospital status unconfirmed when receipt is omitted or mismatched and never claims hospital save succeeded', () => {
    select(); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extractionId: 'run-1', extraction: result, hospitalSave: null });
    fixture.detectChanges();
    const statusEl = fixture.nativeElement.querySelector('.hospital-status');
    expect(statusEl.textContent).toContain('unconfirmed');
    expect(statusEl.getAttribute('data-hospital-status')).toBe('unconfirmed');
  });
  it('resets submitted state on preflight CSRF_INVALID so Extract Note is not permanently locked', () => {
    select(); component.extract();
    http.expectOne(base + '/extract').flush({ code: 'CSRF_INVALID', detail: 'Reload your session before extracting.' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(component.submitted()).toBe(false);
    expect(component.canExtract()).toBe(true);
    expect(fixture.nativeElement.querySelector('.status-button')).toBeNull();
  });
  it('masks and disables UHID while allowing direct OP-number search with single-note auto-load and multi-note selection', () => {
    const uhidInput: HTMLInputElement = fixture.nativeElement.querySelector('#uhid');
    expect(uhidInput).not.toBeNull();
    expect(uhidInput.disabled).toBe(true);
    expect(uhidInput.readOnly).toBe(true);
    expect(uhidInput.getAttribute('aria-disabled')).toBe('true');

    // Single-note OP auto-loads recommendations directly
    component.changeOpNumber('OP-SYN-10');
    component.searchOp();
    http.expectOne(r => r.url === base + '/encounters' && r.params.get('opNumber') === 'OP-SYN-10').flush({ uhid: 'SYN-100', visits: [op] });
    http.expectOne(r => r.url === base + '/recommendations' && r.params.get('opNumber') === 'OP-SYN-10' && r.params.get('opNoteId') === 'note-A').flush(source);
    fixture.detectChanges();
    expect(component.source()?.recommendations).toBe(source.recommendations);
    expect(uhidInput.value).toBe('••••••••');
    expect(fixture.nativeElement.querySelector('.patient-reference').textContent).toContain('••••••••');
    expect(fixture.nativeElement.querySelector('.patient-reference').textContent).not.toContain('SYN-100');

    // Multi-note OP shows all matching notes in #op for explicit selection without auto-loading
    component.changeOpNumber('OP-SYN-10');
    component.searchOp();
    http.expectOne(r => r.url === base + '/encounters' && r.params.get('opNumber') === 'OP-SYN-10').flush({ uhid: 'SYN-100', visits: [op, op2] });
    fixture.detectChanges();
    expect(component.source()).toBeNull();
    expect(fixture.nativeElement.querySelectorAll('#op option')).toHaveLength(3);
  });
  it('allows explicit hospital writeback retry without LLM calls only when committed is false, never when uncertain', () => {
    select(); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extractionId: 'run-1', extraction: result,
      hospitalSave: { status: 'DatabaseUnavailable', committed: null, detail: 'Commit uncertain.', extractionId: result.extractionId } });
    fixture.detectChanges();
    expect(component.hospitalRetryable()).toBe(false);

    select(); component.extract();
    http.expectOne(base + '/extract').flush({ state: 'Completed', extractionId: 'run-1', extraction: result,
      hospitalSave: { status: 'DatabaseUnavailable', committed: false, detail: 'Hospital DB unavailable.', extractionId: result.extractionId } });
    fixture.detectChanges();
    expect(component.hospitalRetryable()).toBe(true);
    component.retryHospitalSave();
    http.expectOne(base + '/writeback/retry').flush({ state: 'Completed', extractionId: 'run-1', extraction: result,
      hospitalSave: { status: 'Saved', committed: true, detail: 'Hospital JSONB save committed and read-back verified.', extractionId: result.extractionId } });
    fixture.detectChanges();
    expect(component.hospitalStatus()).toBe('saved');
    expect(component.hospitalRetryable()).toBe(false);
    http.expectNone(base + '/extract');
  });
  it('opens an exact note by (opNumber, opNoteId) from Multiple Notes without substituting another note sharing the OP', () => {
    component.openExactNote('OP-SYN-10', 'note-B');
    http.expectOne(r => r.url === base + '/encounters' && r.params.get('opNumber') === 'OP-SYN-10').flush({ uhid: 'SYN-100', visits: [op, op2] });
    http.expectOne(r => r.url === base + '/recommendations' && r.params.get('opNumber') === 'OP-SYN-10' && r.params.get('opNoteId') === 'note-B')
      .flush({ ...source, ...op2, recommendations: 'Second note text only.' });
    fixture.detectChanges();
    expect(component.source()?.opNoteId).toBe('note-B');
    expect(component.source()?.recommendations).toBe('Second note text only.');

    // Missing/mismatched note ID fails closed without loading another note
    component.openExactNote('OP-SYN-10', 'note-MISSING');
    http.expectOne(r => r.url === base + '/encounters' && r.params.get('opNumber') === 'OP-SYN-10').flush({ uhid: 'SYN-100', visits: [op, op2] });
    http.expectNone(r => r.url === base + '/recommendations');
    expect(component.source()).toBeNull();
    expect(component.message()).toContain('could not be verified');
  });
});
