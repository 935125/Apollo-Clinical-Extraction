/**
 * HTTP client and response contracts for the single-screen Clinical Workspace
 * (`/api/v1/emr/clinical-workspace`). Binds every extraction, status poll, hospital write-back retry,
 * and file export to the exact source identity (`uhid`, `opNumber`, `opNoteId`, `sourceHash`, `sourceVersion`).
 */
import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ClinicalExtractionResponse } from '../models/extraction.model';

/** Summary of a single outpatient visit note returned by patient or OP-number lookup. */
export interface OpRecord { opNumber: string; opNoteId: string; visitDate: string; }
/** Patient visit directory grouping OP records under a single UHID. */
export interface PatientVisits { uhid: string; visits: OpRecord[]; }
/** Versioned clinical recommendations snapshot anchored by `sourceHash` and `sourceVersion` to detect stale writes. */
export interface RecommendationSnapshot extends OpRecord {
  uhid: string; recommendations: string; sourceHash: string; sourceVersion: string;
  sourceSystem?: string | null; sourceUpdatedAt?: string | null;
}
/** Workspace extraction outcome, export eligibility flag, and hospital database write-back receipt. */
export interface WorkspaceResult {
  state: 'Submitting' | 'Queued' | 'Processing' | 'Completed' | 'Partially Verified' | 'Failed' | 'NotCompleted';
  extractionId: string; extraction: ClinicalExtractionResponse | null;
  exportAllowed?: boolean;
  hospitalSave?: { status: string; committed: boolean | null; detail: string; extractionId: string } | null;
}
/** Stable composite identity for an incoming queue record (never relies on OP number alone). */
export interface IncomingRecommendationIdentity {
  sourceSystem: string;
  opNumber: string;
  opNoteId: string;
}
/** Single row returned by the read-only incoming recommendations queue endpoint. */
export interface IncomingRecommendationItem {
  identity: IncomingRecommendationIdentity;
  maskedUhid: string;
  opNumber: string;
  encounterId: string | null;
  notePreview: string;
  receivedAtUtc: string;
}
/** Paginated response from the incoming recommendations queue endpoint. */
export interface IncomingRecommendationsPage {
  items: IncomingRecommendationItem[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  fromUtc: string;
  toUtc: string;
  retrievedAtUtc: string;
  sourceSystem: string;
  databaseStatus: string;
  limit: number;
  offset: number;
  windowHours: number | null;
}
/** Real backend/database health probe status for the Multiple Notes live connection indicator. */
export interface WorkspaceSourceHealth {
  status: 'Connected' | 'ConfigurationRequired' | 'Unavailable';
  sourceKind: string;
  queueConfigured: boolean;
  checkedAtUtc: string;
  detail: string;
}
/** Filter and pagination query parameters for the incoming recommendations queue. */
export interface IncomingQueueQuery {
  windowHours?: number;
  from?: string;
  to?: string;
  search?: string;
  page?: number;
  pageSize?: number;
}
/** Singleton API client for searching OP visits, loading recommendation snapshots, listing the incoming queue, running extractions, retrying hospital write-back, and downloading exports. */
@Injectable({ providedIn: 'root' })
export class WorkspaceApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/emr/clinical-workspace';
  /** Looks up outpatient visits for a patient by UHID. */
  search(uhid: string) { return this.http.get<PatientVisits>(this.base + '/patients', { params: { uhid } }); }
  /** Looks up outpatient visits matching an OP encounter number. */
  searchByOpNumber(opNumber: string) { return this.http.get<PatientVisits>(this.base + '/encounters', { params: { opNumber } }); }
  /** Lists incoming clinical recommendations within the requested time window using server-side search and pagination. */
  incomingRecommendations(query: IncomingQueueQuery) {
    let params = new HttpParams();
    if (query.windowHours != null) params = params.set('windowHours', String(query.windowHours));
    if (query.from) params = params.set('from', query.from);
    if (query.to) params = params.set('to', query.to);
    if (query.search?.trim()) params = params.set('search', query.search.trim());
    if (query.page != null) params = params.set('page', String(query.page));
    if (query.pageSize != null) params = params.set('pageSize', String(query.pageSize));
    return this.http.get<IncomingRecommendationsPage>(this.base + '/incoming-recommendations', { params });
  }
  /** Probes real backend/database readiness for the Multiple Notes connection indicator without querying patient rows. */
  sourceHealth() {
    return this.http.get<WorkspaceSourceHealth>(this.base + '/source-health');
  }
  /** Loads the immutable recommendations text snapshot and version/hash identity for a selected OP visit. */
  load(uhid: string, op: OpRecord) {
    return this.http.get<RecommendationSnapshot>(this.base + '/recommendations', {
      params: { uhid, opNumber: op.opNumber, opNoteId: op.opNoteId },
    });
  }
  // Extracts the canonical 5-tuple source identity sent on every downstream call to prevent cross-record or stale-note drift.
  private identity(source: RecommendationSnapshot) {
    return { uhid: source.uhid, opNumber: source.opNumber, opNoteId: source.opNoteId,
      sourceHash: source.sourceHash, sourceVersion: source.sourceVersion };
  }
  /** Submits or resumes clinical extraction for the exact `RecommendationSnapshot` identity. */
  extract(source: RecommendationSnapshot) { return this.http.post<WorkspaceResult>(this.base + '/extract', this.identity(source)); }
  /** Retries persisting an already-completed extraction back to the hospital database without re-running LLM inference. */
  retryWriteBack(source: RecommendationSnapshot) { return this.http.post<WorkspaceResult>(this.base + '/writeback/retry', this.identity(source)); }
  /** Reconciles/polls the persisted extraction and hospital write-back status for the exact source snapshot. */
  result(source: RecommendationSnapshot) {
    return this.http.get<WorkspaceResult>(this.base + '/result', { params: new HttpParams({ fromObject: this.identity(source) }) });
  }
  /** Downloads a verified extraction export (`json`, `audit-json`, `fhir`, or `csv`) as a binary Blob response. */
  export(source: RecommendationSnapshot, extractionId: string, format: 'json' | 'audit-json' | 'fhir' | 'csv', reference?: { exportedAt: string; sha256: string }) {
    return this.http.get(this.base + '/export', { params: { ...this.identity(source), extractionId, format,
      ...(reference ? { auditExportedAt: reference.exportedAt, auditSha256: reference.sha256 } : {}) },
      observe: 'response', responseType: 'blob' });
  }
}
