/**
 * Single-screen Apollo Clinical Workspace component.
 * Bootstraps clinician session and CSRF protection, searches outpatient visits by UHID or OP number,
 * loads version-anchored recommendation snapshots, triggers source-verified AI extraction,
 * tracks hospital database write-back receipts (with safe retry rules), and downloads verified exports.
 */
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { EmrApi, Doctor } from '../emr/emr-api';
import { ClinicalExtractionResponse } from '../models/extraction.model';
import { OpRecord, PatientVisits, RecommendationSnapshot, WorkspaceApi, WorkspaceResult } from './workspace-api';

@Component({
  selector: 'apollo-clinical-workspace', standalone: true,
  imports: [CommonModule, FormsModule], templateUrl: './clinical-workspace.html', styleUrl: './clinical-workspace.scss',
})
/** Standalone clinical workspace orchestrating search, snapshot verification, extraction, write-back, and export UI state. */
export class ClinicalWorkspace implements OnInit, OnDestroy {
  private readonly api = inject(WorkspaceApi);
  private readonly session = inject(EmrApi);
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router, { optional: true });
  readonly hasRouter = !!this.router;
  readonly openedFromMultiple = signal(false);
  // Export eligibility and hospital write-back receipt state (`saved`, `disabled`, `failed`, or `unconfirmed`).
  readonly exportAllowed = signal(false);
  readonly hospitalMessage = signal('');
  readonly hospitalStatus = signal<'saved' | 'disabled' | 'failed' | 'unconfirmed'>('unconfirmed');
  readonly hospitalRetryable = signal(false);
  readonly exportLoading = signal(false);
  readonly exportMessage = signal('');
  private exportRequest?: Subscription;
  private auditReference?: { exportedAt: string; sha256: string };
  /** True when extraction is saved, source is intact, session is ready, and no request or export is in flight. */
  readonly canExport = computed(() => this.exportAllowed() && !!this.extraction()?.saved && !!this.source()
    && this.ready() && !this.busy() && !this.exportLoading());
  readonly ready = signal(false);
  readonly query = signal('');
  readonly opQuery = signal('');
  readonly patient = signal<PatientVisits | null>(null);
  readonly maskedUhid = computed(() => this.patient() ? '••••••••' : '');
  readonly selectedKey = signal('');
  readonly source = signal<RecommendationSnapshot | null>(null);
  readonly extraction = signal<ClinicalExtractionResponse | null>(null);
  readonly busy = signal<'search' | 'source' | 'extract' | 'status' | null>(null);
  readonly message = signal('');
  readonly status = signal('');
  /** Server verification state remains visible to the clinician. */
  readonly verificationState = signal<WorkspaceResult['state'] | ''>('');
  readonly medicationsOpen = signal(false);
  readonly investigationsOpen = signal(false);
  readonly followUpsOpen = signal(false);
  readonly careAdviceOpen = signal(false);
  readonly otherOpen = signal(false);
  readonly unresolvedRecommendations = computed(() => this.extraction()?.recommendationCoverage?.items.filter(i => i.disposition === 'requires_review') || []);
  readonly clinicalReviewReasons = computed(() => {
    const value = this.extraction(); if (!value) return [];
    const reasons = (value.validationSummary.audit?.quarantinedFacts || [])
      .map(f => `${this.label(f.entityType)} ${f.candidateIndex + 1}, ${this.label(f.field)}: ${f.reason}`);
    for (const entity of [...value.medications, ...value.investigations])
      for (const finding of entity.findings || [])
        if (finding.severity === 'warning' || finding.severity === 'error') reasons.push(`${entity.name}: ${finding.message}`);
    for (const entity of [...value.followUps || [], ...value.careAdvice || [], ...value.otherRecommendations || []])
      for (const reason of entity.reviewReasons || []) reasons.push(`${entity.instruction}: ${reason}`);
    return [...new Set(reasons)];
  });
  readonly noValidatedRecommendations = computed(() => {
    const value = this.extraction();
    return !!value && ![value.medications, value.investigations, value.followUps, value.careAdvice, value.otherRecommendations].some(items => items?.length);
  });
  readonly submitted = signal(false);
  readonly retryAvailable = signal(false);
  // Monotonically incremented revision counter used to discard stale async responses after navigation or new searches.
  private revision = 0;
  private destroyed = false;
  private request?: Subscription;
  private sessionRequest?: Subscription;
  private sessionInvalidation?: Subscription;
  /** True when the workspace has a verified session, loaded recommendation text, and no prior submission/in-flight call. */
  readonly canExtract = computed(() => this.ready() && !!this.patient() && !!this.source()?.recommendations.trim()
    && !this.busy() && !this.submitted());
  /** Formats model and provider provenance metadata (including reused/recovered indicators) for display. */
  readonly provenance = computed(() => {
    const m = this.extraction()?.modelMetadata;
    if (!m?.inferenceExecuted) return '';
    const provider = m.finalExecutedProvider || m.provider;
    const name = m.model || m.azureDeployment || m.modelDeployment;
    if (!name) return '';
    const origin = m.reusedPersistedResult ? 'Previously saved result · ' : m.recoveredFromStagedResponse ? 'Recovered provider response · ' : '';
    return `${origin}${name} · ${provider === 'MicrosoftFoundry' || provider === 'foundry' ? 'Microsoft Foundry' : provider || '_'}`;
  });
  /** Probes `/auth/me` for an active session; falls back to `/auth/dev-session` (server-restricted to dev loopback), then loads CSRF. */
  async ngOnInit() {
    this.sessionInvalidation = this.session.sessionInvalidated.subscribe(() => this.clearSessionState());
    // Existing authenticated session first; Development loopback bootstrap remains server restricted.
    try {
      this.sessionRequest = this.http.get<Doctor>('/api/v1/emr/auth/me').subscribe({
        next: doctor => { this.session.acceptDoctor(doctor); void this.finishSession(); },
        error: () => {
          if (this.destroyed) return;
          this.sessionRequest = this.http.post<Doctor>('/api/v1/emr/auth/dev-session', {}).subscribe({
            next: doctor => { this.session.acceptDoctor(doctor); void this.finishSession(); },
            error: () => this.message.set('An authorized clinician session is required. Sign in through your clinical portal.'),
          });
        },
      });
    } catch { this.message.set('The clinical service is unavailable.'); }
  }
  /** Acquires the `XSRF-TOKEN` cookie before enabling interactive workspace actions (`ready = true`). */
  private finishSession() {
    if (this.destroyed) return;
    this.sessionRequest = this.http.get('/api/v1/emr/auth/csrf').subscribe({
      next: () => {
        if (this.destroyed) return;
        this.ready.set(true);
        const params = this.route?.snapshot.queryParamMap;
        if (params?.get('from') === 'multiple') {
          this.openedFromMultiple.set(true);
        }
        const opNumber = params?.get('opNumber')?.trim();
        const opNoteId = params?.get('opNoteId')?.trim();
        if (opNumber && opNoteId) {
          this.openExactNote(opNumber, opNoteId);
        }
      },
      error: () => this.message.set('Your security token could not be loaded. Reload the page.'),
    });
  }
  /** Navigates to Multiple Notes queue mode (preserving in-memory queue filters). */
  openMultipleNotes() { void this.router?.navigate(['/multiple-notes']); }
  /** Loads an exact encounter note identified by `(opNumber, opNoteId)` when opened from Multiple Notes mode. */
  openExactNote(opNumber: string, opNoteId: string) {
    const trimmedOp = opNumber.trim();
    const trimmedNoteId = opNoteId.trim();
    if (!trimmedOp || !trimmedNoteId || !this.ready()) return;
    this.changeOpNumber(trimmedOp);
    const revision = this.revision;
    this.busy.set('search');
    this.request = this.api.searchByOpNumber(trimmedOp).subscribe({
      next: patient => {
        if (revision !== this.revision) return;
        this.patient.set(patient);
        this.busy.set(null);
        const matches = patient.visits.filter(v => v.opNumber === trimmedOp && v.opNoteId === trimmedNoteId);
        if (matches.length !== 1) {
          this.message.set('The selected clinical note could not be verified or is no longer available.');
          return;
        }
        this.selectOp(this.key(matches[0]));
      },
      error: error => this.fail(error, revision),
    });
  }
  /** Builds a deterministic composite key (`[opNumber, opNoteId]`) identifying an OP note in dropdowns. */
  key(op: OpRecord) { return JSON.stringify([op.opNumber, op.opNoteId]); }
  /** Returns true when multiple notes exist under the same OP number so the UI can disambiguate them. */
  multipleNotes(op: OpRecord) { return (this.patient()?.visits.filter(v => v.opNumber === op.opNumber).length || 0) > 1; }
  /** Clears extraction output, hospital write-back receipt, export state, and collapsible result sections. */
  private resetResult() {
    this.auditReference = undefined;
    this.retryAvailable.set(false);
    this.exportRequest?.unsubscribe(); this.exportRequest = undefined;
    this.exportAllowed.set(false); this.hospitalMessage.set(''); this.hospitalStatus.set('unconfirmed'); this.hospitalRetryable.set(false); this.exportLoading.set(false); this.exportMessage.set('');
    this.extraction.set(null); this.status.set(''); this.verificationState.set(''); this.submitted.set(false);
    this.medicationsOpen.set(false); this.investigationsOpen.set(false);
    this.followUpsOpen.set(false); this.careAdviceOpen.set(false); this.otherOpen.set(false);
  }
  /** Cancels any active API request and bumps `revision` so late callbacks from superseded actions are ignored. */
  private detach() { this.request?.unsubscribe(); this.request = undefined; this.revision++; this.busy.set(null); this.message.set(''); }
  private clearSessionState() {
    this.detach(); this.sessionRequest?.unsubscribe(); this.ready.set(false);
    this.query.set(''); this.opQuery.set(''); this.patient.set(null); this.selectedKey.set(''); this.source.set(null); this.resetResult();
    this.status.set('Session ended'); this.message.set('Your session has ended. Sign in again to continue.');
  }
  /** Updates the UHID search input and clears previously loaded patient, OP selection, source, and results. */
  changeUhid(value: string) {
    this.detach(); this.query.set(value); this.patient.set(null); this.selectedKey.set(''); this.source.set(null); this.resetResult();
  }
  /** Updates the OP-number search input and clears previously loaded patient, OP selection, source, and results. */
  changeOpNumber(value: string) {
    this.detach(); this.opQuery.set(value); this.patient.set(null); this.selectedKey.set(''); this.source.set(null); this.resetResult();
  }
  /** Looks up patient OP visits by UHID and verifies the returned UHID matches the active query/revision. */
  search() {
    const uhid = this.query().trim();
    if (!uhid || !this.ready()) return;
    this.changeUhid(uhid); const revision = this.revision; this.busy.set('search');
    this.request = this.api.search(uhid).subscribe({
      next: patient => {
        if (revision !== this.revision || patient.uhid !== uhid) return;
        this.patient.set(patient); this.busy.set(null);
        if (!patient.visits.length) this.message.set('No OP visits available for this patient.');
      }, error: error => this.fail(error, revision),
    });
  }
  /** Looks up visits by OP number and auto-selects the record when exactly one visit note matches. */
  searchOp() {
    const opNumber = this.opQuery().trim();
    if (!opNumber || !this.ready()) return;
    this.changeOpNumber(opNumber); const revision = this.revision; this.busy.set('search');
    this.request = this.api.searchByOpNumber(opNumber).subscribe({
      next: patient => {
        if (revision !== this.revision) return;
        this.patient.set(patient); this.busy.set(null);
        if (!patient.visits.length) {
          this.message.set('No OP visits available for this OP number.');
          return;
        }
        if (patient.visits.length === 1) {
          this.selectOp(this.key(patient.visits[0]));
        }
      }, error: error => this.fail(error, revision),
    });
  }
  /** Loads the recommendations snapshot for the chosen OP record and verifies its returned `(uhid, opNumber, opNoteId)` identity. */
  selectOp(key: string) {
    this.detach(); this.selectedKey.set(key); this.source.set(null); this.resetResult();
    const patient = this.patient(), op = patient?.visits.find(v => this.key(v) === key);
    if (!patient || !op) return;
    const revision = this.revision; this.busy.set('source');
    this.request = this.api.load(patient.uhid, op).subscribe({
      next: source => {
        if (revision !== this.revision) return;
        if (source.uhid !== patient.uhid || source.opNumber !== op.opNumber || source.opNoteId !== op.opNoteId) {
          this.busy.set(null); this.message.set('The source identity could not be verified. Select the OP record again.'); return;
        }
        this.source.set(source); this.busy.set(null);
      }, error: error => this.fail(error, revision),
    });
  }
  /** Submits the currently loaded recommendation snapshot for clinical extraction and locks duplicate submissions. */
  extract() {
    const source = this.source(); if (!source || !this.canExtract()) return;
    this.resetResult(); this.submitted.set(true); this.busy.set('extract'); this.status.set('Submitting'); this.message.set('');
    const revision = this.revision;
    this.request = this.api.extract(source).subscribe({
      next: result => this.receive(result, revision), error: error => this.fail(error, revision, true),
    });
  }
  /** Retries a transient 503 extraction failure against the same source identity and server execution ledger. */
  retryExtraction() {
    const source = this.source();
    if (!source || !this.retryAvailable() || this.busy()) return;
    // Reuse the exact source identity and server execution ledger. Never create a new job to bypass its limits.
    this.retryAvailable.set(false); this.busy.set('extract'); this.status.set('Retrying with Microsoft Foundry'); this.message.set('');
    const revision = this.revision;
    this.request = this.api.extract(source).subscribe({
      next: result => this.receive(result, revision), error: error => this.fail(error, revision, true),
    });
  }
  /** Polls `/result` to reconcile completion and hospital write-back status after a submission. */
  checkStatus() {
    const source = this.source(); if (!source || this.busy() || !this.submitted()) return;
    this.busy.set('status'); this.message.set(''); const revision = this.revision;
    this.request = this.api.result(source).subscribe({
      next: result => this.receive(result, revision), error: error => this.fail(error, revision, true),
    });
  }
  /** Retries hospital database write-back for a confirmed-uncommitted failure without invoking the LLM again. */
  retryHospitalSave() {
    const source = this.source();
    if (!source || !this.hospitalRetryable() || this.busy()) return;
    // Explicit retry of hospital writeback only; backend reuses the persisted extraction with zero LLM calls.
    this.hospitalRetryable.set(false); this.busy.set('status'); this.message.set(''); const revision = this.revision;
    this.request = this.api.retryWriteBack(source).subscribe({
      next: result => this.receive(result, revision), error: error => this.fail(error, revision, false),
    });
  }
  /**
   * Reconciles a `WorkspaceResult` response: verifies exact 5-tuple source identity match,
   * updates extraction/export state, and maps the `hospitalSave` receipt into UI status and safe retry eligibility.
   */
  private receive(result: WorkspaceResult, revision: number) {
    if (revision !== this.revision) return;
    this.busy.set(null);
    this.retryAvailable.set(false);
    if (result.extraction?.validationSummary.hasErrors) {
      this.resetResult(); this.status.set('Failed');
      this.message.set('The extraction failed clinical validation. Review the source before retrying.'); return;
    }
    if (result.extraction && result.extraction.saved && ['Completed', 'Partially Verified'].includes(result.state)) {
      const identity = result.extraction.modelMetadata.sourceIdentity;
      const source = this.source();
      if (!source || !identity || identity.uhid !== source.uhid || identity.opNumber !== source.opNumber
        || identity.opNoteId !== source.opNoteId || identity.sourceHash !== source.sourceHash || identity.sourceVersion !== source.sourceVersion) {
        this.message.set('The extraction source could not be verified. Select the OP record again.'); this.status.set('Failed'); return;
      }
      this.extraction.set(result.extraction);
      this.exportAllowed.set(result.exportAllowed === true);
      const receipt = result.hospitalSave;
      if (receipt && receipt.extractionId === result.extraction.extractionId) {
        this.hospitalMessage.set(receipt.detail);
        this.hospitalStatus.set(
          (receipt.status === 'Saved' || receipt.status === 'AlreadySaved') && receipt.committed === true ? 'saved'
          : receipt.status === 'Disabled' ? 'disabled'
          : 'failed'
        );
        // Never allow blind retry when commit outcome is uncertain (committed === null).
        this.hospitalRetryable.set(receipt.committed === false && ['DatabaseUnavailable', 'Unauthorized'].includes(receipt.status));
      } else {
        this.hospitalMessage.set('Hospital save status is unconfirmed.');
        this.hospitalStatus.set('unconfirmed');
        this.hospitalRetryable.set(false);
      }
      this.medicationsOpen.set(false); this.investigationsOpen.set(false);
      this.followUpsOpen.set(false); this.careAdviceOpen.set(false); this.otherOpen.set(false);
    }
    this.verificationState.set(result.state);
    this.status.set(
      result.state === 'NotCompleted' ? 'Result not yet available'
      : result.state === 'Partially Verified' ? 'Partially verified — clinical review required'
      : result.state
    );
  }
  /**
   * Handles API errors while distinguishing transient retryable 503 failures from preflight rejections
   * (`CLOUD_PROCESSING_NOT_APPROVED`, `CSRF_INVALID`, `SOURCE_CHANGED`, 4xx) that unlock resubmission.
   */
  private fail(error: HttpErrorResponse, revision: number, extraction = false) {
    if (revision !== this.revision) return;
    if (error.status === 401) { this.session.invalidateSession(); return; }
    this.busy.set(null);
    if (extraction) this.status.set('Failed');
    if (extraction) this.retryAvailable.set(error.status === 503 && !!error.error?.code &&
      !['AZURE_TIMEOUT', 'AZURE_UNREACHABLE'].includes(error.error.code));
    if (error.error?.code === 'CLOUD_PROCESSING_NOT_APPROVED') {
      this.status.set('Blocked');
      this.submitted.set(false); // Preflight denial: no inference/job exists to reconcile or refresh.
    }
    if (extraction && (error.error?.code === 'CSRF_INVALID' || error.error?.code === 'SOURCE_CHANGED'
      || error.status === 400 || error.status === 401 || error.status === 403 || error.status === 404)) {
      this.submitted.set(false); // Preflight rejection occurred before inference; do not lock Extract Note or suggest status polling.
    }
    this.message.set(error.status === 401 ? 'Your session has expired. Sign in through your clinical portal.' :
      error.status === 404 ? 'Record not found or access is not authorized.' :
      error.error?.detail || 'The clinical service could not complete this request.');
    if (error.error?.code === 'SOURCE_CHANGED') { this.source.set(null); this.extraction.set(null); this.exportAllowed.set(false); this.hospitalMessage.set(''); this.hospitalStatus.set('unconfirmed'); }
  }
  /** Returns trimmed text or `'_'` as a compact placeholder for undocumented table cells. */
  display(value: string | null | undefined) { return value?.trim() ? value : '_'; }
  /** Downloads a verified extraction artifact (`json`, `audit-json`, `fhir`, or `csv`) via object URL and revokes it afterward. */
  download(format: 'json' | 'audit-json' | 'fhir' | 'csv') {
    const source = this.source(), extraction = this.extraction();
    if (!source || !extraction || !this.canExport()) return;
    this.exportLoading.set(true); this.exportMessage.set('Preparing download…');
    const revision = this.revision;
    this.exportRequest = this.api.export(source, extraction.extractionId, format, format === 'audit-json' ? this.auditReference : undefined).subscribe({
      next: response => {
        if (revision !== this.revision || this.destroyed) return;
        let url: string | undefined;
        try {
          if (!response.body?.size) throw new Error('Empty export');
          if (format === 'json') {
            const exportedAt = response.headers.get('X-Apollo-Audit-Exported-At'), sha256 = response.headers.get('X-Apollo-Audit-Sha256');
            this.auditReference = exportedAt && sha256 && /^[a-f0-9]{64}$/i.test(sha256) && Number.isFinite(Date.parse(exportedAt)) ? { exportedAt, sha256 } : undefined;
          }
          url = URL.createObjectURL(response.body);
          const anchor = this.document.createElement('a');
          anchor.href = url;
          // Filename contains only the verified extraction UUID, never patient/encounter information.
          const safeId = extraction.extractionId.replace(/[^a-zA-Z0-9-]/g, '');
          const ext = format === 'fhir' ? 'fhir.json' : format === 'audit-json' ? 'audit.json' : format;
          const label = format === 'audit-json' ? 'Full audit JSON' : format.toUpperCase();
          anchor.download = `apollo-extraction-${safeId}.${ext}`;
          this.document.body.append(anchor); anchor.click(); anchor.remove();
          this.exportMessage.set(`${label} download ready.`);
        } catch { this.exportMessage.set('The download could not be prepared. Please try again.'); }
        finally { if (url) URL.revokeObjectURL(url); this.exportLoading.set(false); }
      },
      error: async (error: HttpErrorResponse) => {
        if (revision !== this.revision || this.destroyed) return;
        if (error.status === 401) { this.session.invalidateSession(); return; }
        let code: string | undefined;
        try { code = JSON.parse(await (error.error instanceof Blob ? error.error.text() : Promise.resolve('{}'))).code; } catch { /* Safe generic feedback */ }
        if (revision !== this.revision || this.destroyed) return;
        this.exportLoading.set(false);
        this.exportMessage.set(error.status === 401 ? 'Your session has expired. Sign in again.' :
          error.status === 404 || error.status === 403 ? 'Export is unavailable or access is not authorized.' :
          code === 'SOURCE_CHANGED' ? 'Recommendations have changed. Select the OP record again.' :
          code === 'PARTIAL_EXPORT_NOT_APPROVED' ? 'Clinical review is required before this extraction can be exported.' :
          code === 'AUDIT_REFERENCE_UNAVAILABLE' ? 'Audit details have changed. Download a fresh JSON export before its full audit.' :
          error.status === 429 ? 'The export service is busy. Please try again shortly.' : 'The export could not be prepared. Please try again.');
        if (error.status === 401 || error.status === 403 || error.status === 404 || code === 'SOURCE_CHANGED') this.exportAllowed.set(false);
      },
    });
  }
  /** Joins required follow-up document labels into a comma-separated display string. */
  documents(values: string[] | null | undefined) { return values?.length ? values.join(', ') : '_'; }
  /** Converts snake_case enum tokens into space-separated labels. */
  label(value: string | null | undefined) { return value ? value.replaceAll('_', ' ') : '_'; }
  /** Resolves the most specific medication administration schedule or fallback instructions string. */
  administration(med: import('../models/extraction.model').ExtractedMedication) {
    return med.provenance?.clinicalContext?.administration || med.provenance?.clinicalContext?.administrationSchedule || med.instructions || null;
  }
  /** Maps backend assertion status codes (`new_order`, `continued`, `allergy`, etc.) to clinician-readable labels. */
  assertion(value: string | null | undefined) {
    const labels: Record<string, string> = { new_order: 'New order', current_medication: 'Continued', continued: 'Continued',
      historical: 'Historical', discontinued: 'Discontinued', held: 'Held', conditional: 'Conditional', allergy: 'Allergy',
      uncertain: 'Uncertain', planned: 'Planned', scheduled: 'Scheduled', completed: 'Completed',
      result_documented: 'Result documented', negated: 'Negated', recommended: 'Recommended' };
    return value ? labels[value] || value.replaceAll('_', ' ') : '_';
  }
  /** Marks the component destroyed and cancels all active API, export, and session subscriptions. */
  ngOnDestroy() { this.destroyed = true; this.detach(); this.exportRequest?.unsubscribe(); this.sessionRequest?.unsubscribe(); this.sessionInvalidation?.unsubscribe(); }
}
