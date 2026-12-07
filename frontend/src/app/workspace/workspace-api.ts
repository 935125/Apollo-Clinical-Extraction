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
/** Singleton API client for searching OP visits, loading recommendation snapshots, running extractions, retrying hospital write-back, and downloading exports. */
@Injectable({ providedIn: 'root' })
export class WorkspaceApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/emr/clinical-workspace';
  /** Looks up outpatient visits for a patient by UHID. */
  search(uhid: string) { return this.http.get<PatientVisits>(this.base + '/patients', { params: { uhid } }); }
  /** Looks up outpatient visits matching an OP encounter number. */
  searchByOpNumber(opNumber: string) { return this.http.get<PatientVisits>(this.base + '/encounters', { params: { opNumber } }); }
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
  export(source: RecommendationSnapshot, extractionId: string, format: 'json' | 'audit-json' | 'fhir' | 'csv') {
    return this.http.get(this.base + '/export', { params: { ...this.identity(source), extractionId, format },
      observe: 'response', responseType: 'blob' });
  }
}
