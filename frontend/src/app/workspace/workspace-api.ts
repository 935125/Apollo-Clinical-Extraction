import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ClinicalExtractionResponse } from '../models/extraction.model';

export interface OpRecord { opNumber: string; opNoteId: string; visitDate: string; }
export interface PatientVisits { uhid: string; visits: OpRecord[]; }
export interface RecommendationSnapshot extends OpRecord {
  uhid: string; recommendations: string; sourceHash: string; sourceVersion: string;
  sourceSystem?: string | null; sourceUpdatedAt?: string | null;
}
export interface WorkspaceResult {
  state: 'Submitting' | 'Queued' | 'Processing' | 'Completed' | 'Partially Verified' | 'Failed' | 'NotCompleted';
  extractionId: string; extraction: ClinicalExtractionResponse | null;
  exportAllowed?: boolean;
  hospitalSave?: { status: string; committed: boolean | null; detail: string; extractionId: string } | null;
}
@Injectable({ providedIn: 'root' })
export class WorkspaceApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/emr/clinical-workspace';
  search(uhid: string) { return this.http.get<PatientVisits>(this.base + '/patients', { params: { uhid } }); }
  searchByOpNumber(opNumber: string) { return this.http.get<PatientVisits>(this.base + '/encounters', { params: { opNumber } }); }
  load(uhid: string, op: OpRecord) {
    return this.http.get<RecommendationSnapshot>(this.base + '/recommendations', {
      params: { uhid, opNumber: op.opNumber, opNoteId: op.opNoteId },
    });
  }
  private identity(source: RecommendationSnapshot) {
    return { uhid: source.uhid, opNumber: source.opNumber, opNoteId: source.opNoteId,
      sourceHash: source.sourceHash, sourceVersion: source.sourceVersion };
  }
  extract(source: RecommendationSnapshot) { return this.http.post<WorkspaceResult>(this.base + '/extract', this.identity(source)); }
  retryWriteBack(source: RecommendationSnapshot) { return this.http.post<WorkspaceResult>(this.base + '/writeback/retry', this.identity(source)); }
  result(source: RecommendationSnapshot) {
    return this.http.get<WorkspaceResult>(this.base + '/result', { params: new HttpParams({ fromObject: this.identity(source) }) });
  }
  export(source: RecommendationSnapshot, extractionId: string, format: 'json' | 'audit-json' | 'fhir' | 'csv') {
    return this.http.get(this.base + '/export', { params: { ...this.identity(source), extractionId, format },
      observe: 'response', responseType: 'blob' });
  }
}
