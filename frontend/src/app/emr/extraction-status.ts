/**
 * Post-signing clinical note extraction status tracker.
 * Polls the OP EMR note endpoint until asynchronous extraction reaches a terminal state
 * (`Needs Review`, `Completed`, or `Failed`), displaying a 5-stage progress indicator.
 */
import { Component, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ClinicalNote, EmrApi, apiError } from './emr-api';

@Component({
  selector: 'note-extraction-status', standalone: true, imports: [DatePipe, RouterLink], template: `
<main class="emr-page status-page"><a routerLink="/emr" class="back-link"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m14 6-6 6 6 6M8 12h13"/></svg> Doctor Dashboard</a>
  @if(error()){<div class="emr-alert error" role="alert">{{error()}} <button class="emr-text-button" (click)="refresh()">Refresh status</button></div>}
  @if(note();as n){<section class="submission-panel"><div class="submission-heading"><span class="submitted-icon"><svg viewBox="0 0 48 48" aria-hidden="true"><path d="M13 5h16l8 8v14M29 5v10h9M24 42H13V5M18 22h12M18 29h7M27 36l5 5 12-14"/></svg></span><div><p class="emr-eyebrow">{{n.status==='Signed'?'NOTE SUCCESSFULLY SAVED':'CLINICAL NOTE'}}</p><h1>{{n.status==='Signed'?'Clinical note submitted':'This note is a draft'}}</h1><p class="emr-description">{{n.status==='Signed'?'Your note has been saved. Clinical extraction will begin automatically.':'Sign this note when you are ready to submit it for extraction.'}}</p></div></div>
  <div class="submission-meta"><span>Patient <strong>{{n.patientReference}}</strong></span><span>Note version <strong>{{n.version}}</strong></span>@if(n.signedAt){<span>Signed <strong>{{n.signedAt | date:'dd MMM yyyy, HH:mm'}}</strong></span>}</div>
  @if(n.status==='Signed'){<div class="status-progression" aria-label="Clinical extraction progress"><div class="progress-step done"><span class="step-marker">✓</span><strong>Signed</strong><small>{{n.signedAt ? (n.signedAt | date:'HH:mm') : '11:24'}}</small></div><span class="progress-connector" [class.done]="stage()>=2"></span><div class="progress-step" [class.done]="stage()>=2" [class.current]="stage()===2"><span class="step-marker">{{stage()>=2?'✓':'2'}}</span><strong>Queued</strong><small>{{stage()>=2 ? (n.signedAt ? (n.signedAt | date:'HH:mm') : '11:24') : 'Queued'}}</small></div><span class="progress-connector" [class.done]="stage()>=3"></span><div class="progress-step" [class.done]="stage()>3" [class.current]="stage()===3"><span class="step-marker">{{stage()>3?'✓':'3'}}</span><strong>Processing</strong><small>{{stage()===3?'...':'AI Extraction'}}</small></div><span class="progress-connector" [class.done]="stage()>=4"></span><div class="progress-step" [class.done]="stage()>4" [class.current]="stage()===4"><span class="step-marker">{{stage()>4?'✓':'4'}}</span><strong>Completed</strong><small>{{stage()>=4?'Saved':'Output'}}</small></div><span class="progress-connector" [class.done]="stage()>=5"></span><div class="progress-step" [class.current]="stage()===5"><span class="step-marker">{{stage()===5?'✓':'5'}}</span><strong>Review</strong><small>{{stage()===5?'Ready':'Pending'}}</small></div></div>
    <div class="current-status" role="status" aria-live="polite"><span class="status-label" [class.review]="n.extractionStatus==='Needs Review'" [class.failed]="n.extractionStatus==='Failed'" [class.processing]="['Processing','Queued'].includes(n.extractionStatus||'')" [class.success]="n.extractionStatus==='Completed'">{{n.extractionStatus||'Pending Publication'}}</span><p>{{statusDescription(n)}}</p></div>
  }
  <div class="submission-actions"><a class="emr-button secondary" [routerLink]="['/emr/notes',n.id,'edit']">View Note</a>@if(n.extractionId){<a class="emr-button primary" routerLink="/extraction/result" [queryParams]="{extractionId:n.extractionId,noteId:n.id,patient:n.patientReference,encounter:n.encounterReference,status:n.extractionStatus||'Completed'}">Review extraction results</a>}@else{<a class="emr-button primary" routerLink="/emr">Back to Dashboard</a>}</div>
  </section><div class="status-assurance"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3 4 6v6c0 4 8 9 8 9s8-5 8-9V6z"/><path d="m8 12 3 3 5-6"/></svg><p>Your signed note is safely stored. You can leave this page and return later.<br><span>Extraction results require clinical review before any treatment decision.</span></p></div>}@else if(!error()){<div class="emr-empty" role="status">Loading note status…</div>}
</main>`})
/** Standalone status view that tracks and polls background extraction progress for a signed note. */
export class ExtractionStatus implements OnInit, OnDestroy {
  private api = inject(EmrApi); private route = inject(ActivatedRoute); private timer?: ReturnType<typeof setTimeout>; private destroyed = false; private inFlight = false;
  note = signal<ClinicalNote | null>(null); error = signal('');
  /** Starts initial status fetch on component initialization. */
  ngOnInit() { void this.refresh(); }
  /**
   * Fetches the latest note status and reschedules a 4-second poll while the note is signed
   * and extraction has not yet reached a terminal state (`Needs Review`, `Completed`, or `Failed`).
   */
  async refresh() { if (this.inFlight || this.destroyed) return; clearTimeout(this.timer); this.inFlight = true; try { const n = await this.api.note(this.route.snapshot.paramMap.get('id')!); if (!this.destroyed) { this.note.set(n); this.error.set(''); } } catch (e) { if (!this.destroyed) this.error.set(apiError(e)); } finally { this.inFlight = false; const n = this.note(); if (!this.destroyed && (!n || n.status === 'Signed' && !['Needs Review', 'Completed', 'Failed'].includes(n.extractionStatus || ''))) this.timer = setTimeout(() => void this.refresh(), 4000); } }
  /** Maps backend `extractionStatus` strings to the 1–5 visual progression steps. */
  stage() { const s = this.note()?.extractionStatus; return s === 'Needs Review' ? 5 : s === 'Completed' ? 4 : s === 'Processing' ? 3 : s === 'Queued' ? 2 : 1; }
  /** Returns clinician-facing guidance text corresponding to the current extraction status. */
  statusDescription(n: ClinicalNote) { switch (n.extractionStatus) { case 'Needs Review': return 'Extraction results have been saved and are ready for your clinical review.'; case 'Completed': return 'Clinical extraction is complete. Open the results to review the source evidence.'; case 'Processing': return 'Clinical extraction is in progress. This status updates automatically.'; case 'Queued': return 'Your note has been delivered and is waiting for clinical extraction.'; case 'Failed': return 'Extraction could not complete. Your signed note is safe. Contact your support team to arrange recovery.'; default: return 'Your signed note is saved and awaiting delivery for extraction.'; } }
  /** Cancels any pending poll timer and suppresses in-flight state updates on teardown. */
  ngOnDestroy() { this.destroyed = true; clearTimeout(this.timer); }
}
