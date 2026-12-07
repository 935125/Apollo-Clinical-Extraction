/**
 * Multiple Notes — Live Incoming Clinical Recommendations Queue component.
 * Bootstraps clinician session and CSRF protection, verifies real backend/database
 * source health, queries incoming notes filtered by createddate time windows, search,
 * and server-side pagination, and navigates to the existing Single Note workspace
 * using each row's exact composite identity (opNumber + opNoteId).
 */
import { CommonModule } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { Doctor, EmrApi } from '../emr/emr-api';
import {
  IncomingQueueQuery,
  IncomingRecommendationItem,
  IncomingRecommendationsPage,
  WorkspaceApi,
  WorkspaceSourceHealth,
} from './workspace-api';
import { TimeWindowPreset, WorkspaceQueueState } from './workspace-queue-state';

export type QueueViewState =
  | 'initializing'
  | 'loading'
  | 'ready'
  | 'empty'
  | 'configuration-missing'
  | 'database-unavailable'
  | 'error'
  | 'session-ended';

@Component({
  selector: 'apollo-incoming-recommendations',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './incoming-recommendations.html',
  styleUrl: './incoming-recommendations.scss',
})
export class IncomingRecommendations implements OnInit, OnDestroy {
  private readonly api = inject(WorkspaceApi);
  private readonly session = inject(EmrApi);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly queueState = inject(WorkspaceQueueState);

  readonly ready = signal(false);
  readonly loading = signal(false);
  readonly healthStatus = signal<'Checking' | WorkspaceSourceHealth['status']>('Checking');
  readonly healthDetail = signal('Checking clinical database connectivity…');
  readonly viewState = signal<QueueViewState>('initializing');
  readonly errorMessage = signal('');
  readonly validationMessage = signal('');

  readonly preset = this.queueState.preset;
  readonly customFrom = this.queueState.customFrom;
  readonly customTo = this.queueState.customTo;
  readonly searchQuery = this.queueState.search;
  readonly page = this.queueState.page;
  readonly pageSize = this.queueState.pageSize;

  readonly items = signal<IncomingRecommendationItem[]>([]);
  readonly totalCount = signal(0);
  readonly totalPages = signal(0);
  readonly activeFromUtc = signal<string | null>(null);
  readonly activeToUtc = signal<string | null>(null);
  readonly lastRefreshedUtc = signal<string | null>(null);
  readonly stale = signal(false);
  readonly staleReason = signal('');

  readonly hasLoadedOnce = computed(() => this.lastRefreshedUtc() !== null);
  readonly canPrevious = computed(() => this.ready() && !this.loading() && this.page() > 1);
  readonly canNext = computed(() => this.ready() && !this.loading() && this.page() < this.totalPages());

  readonly rangeSummary = computed(() => {
    const from = this.activeFromUtc();
    const to = this.activeToUtc();
    if (!from || !to) return '';
    return `${this.formatLocalTimestamp(from)} – ${this.formatLocalTimestamp(to)}`;
  });

  readonly pageSummary = computed(() => {
    const total = this.totalCount();
    const count = this.items().length;
    if (total === 0 || count === 0) return '0 matching recommendations';
    const start = (this.page() - 1) * this.pageSize() + 1;
    const end = start + count - 1;
    return `Showing ${start}–${end} of ${total} recommendation${total === 1 ? '' : 's'}`;
  });

  readonly healthLabel = computed(() => {
    switch (this.healthStatus()) {
      case 'Connected':
        return 'Database Connected';
      case 'ConfigurationRequired':
        return 'Configuration Required';
      case 'Unavailable':
        return 'Database Unavailable';
      default:
        return 'Checking Database…';
    }
  });

  readonly pageSizeOptions = [10, 25, 50, 100];

  private destroyed = false;
  private revision = 0;
  private sessionRequest?: Subscription;
  private healthRequest?: Subscription;
  private queueRequest?: Subscription;
  private sessionInvalidation?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;

  private readonly dateFormatter = new Intl.DateTimeFormat(undefined, {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    timeZoneName: 'short',
  });

  ngOnInit() {
    this.sessionInvalidation = this.session.sessionInvalidated.subscribe(() => this.clearSessionState());
    this.bootstrapSession();
  }

  private bootstrapSession() {
    try {
      this.sessionRequest = this.http.get<Doctor>('/api/v1/emr/auth/me').subscribe({
        next: doctor => {
          this.session.acceptDoctor(doctor);
          this.finishSession();
        },
        error: () => {
          if (this.destroyed) return;
          this.sessionRequest = this.http.post<Doctor>('/api/v1/emr/auth/dev-session', {}).subscribe({
            next: doctor => {
              this.session.acceptDoctor(doctor);
              this.finishSession();
            },
            error: () => {
              this.ready.set(false);
              this.healthStatus.set('Unavailable');
              this.viewState.set('error');
              this.errorMessage.set('An authorized clinician session is required. Sign in through your clinical portal.');
            },
          });
        },
      });
    } catch {
      this.ready.set(false);
      this.healthStatus.set('Unavailable');
      this.viewState.set('error');
      this.errorMessage.set('The clinical service is unavailable.');
    }
  }

  private finishSession() {
    if (this.destroyed) return;
    this.sessionRequest = this.http.get('/api/v1/emr/auth/csrf').subscribe({
      next: () => {
        if (this.destroyed) return;
        this.ready.set(true);
        this.loadHealth();
        this.loadQueue();
      },
      error: () => {
        this.ready.set(false);
        this.viewState.set('error');
        this.errorMessage.set('Your security token could not be loaded. Reload the page.');
      },
    });
  }

  private loadHealth() {
    this.healthRequest?.unsubscribe();
    this.healthStatus.set('Checking');
    this.healthRequest = this.api.sourceHealth().subscribe({
      next: health => {
        if (this.destroyed) return;
        this.healthStatus.set(health.status);
        this.healthDetail.set(health.detail);
      },
      error: (err: HttpErrorResponse) => {
        if (this.destroyed) return;
        if (err.status === 401) {
          this.session.invalidateSession();
          return;
        }
        this.healthStatus.set('Unavailable');
        this.healthDetail.set('Unable to verify clinical database status.');
      },
    });
  }

  selectPreset(nextPreset: TimeWindowPreset) {
    this.validationMessage.set('');
    this.preset.set(nextPreset);
    if (nextPreset === 'custom') {
      if (!this.customFrom() || !this.customTo()) {
        const now = new Date();
        const start = new Date(now.getTime() - 60 * 60 * 1000);
        this.customTo.set(this.toLocalInputValue(now));
        this.customFrom.set(this.toLocalInputValue(start));
      }
      return;
    }
    this.page.set(1);
    this.loadQueue();
  }

  applyCustomRange() {
    this.validationMessage.set('');
    const fromVal = this.customFrom().trim();
    const toVal = this.customTo().trim();
    if (!fromVal || !toVal) {
      this.validationMessage.set('Select both a start and end date/time.');
      return;
    }
    const fromDate = new Date(fromVal);
    const toDate = new Date(toVal);
    if (!Number.isFinite(fromDate.getTime()) || !Number.isFinite(toDate.getTime())) {
      this.validationMessage.set('Enter valid start and end timestamps.');
      return;
    }
    if (fromDate.getTime() > toDate.getTime()) {
      this.validationMessage.set('Start timestamp must be earlier than or equal to end timestamp.');
      return;
    }
    this.page.set(1);
    this.loadQueue();
  }

  onSearchInput(value: string) {
    this.searchQuery.set(value);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => {
      if (this.destroyed || !this.ready()) return;
      this.page.set(1);
      this.loadQueue();
    }, 300);
  }

  submitSearch() {
    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
      this.searchTimer = undefined;
    }
    if (!this.ready()) return;
    this.page.set(1);
    this.loadQueue();
  }

  clearSearch() {
    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
      this.searchTimer = undefined;
    }
    this.searchQuery.set('');
    if (!this.ready()) return;
    this.page.set(1);
    this.loadQueue();
  }

  changePageSize(size: number) {
    const parsed = Number(size);
    if (!Number.isFinite(parsed) || parsed < 1 || parsed > 100) return;
    this.pageSize.set(parsed);
    this.page.set(1);
    if (this.ready()) this.loadQueue();
  }

  previousPage() {
    if (!this.canPrevious()) return;
    this.page.update(p => Math.max(1, p - 1));
    this.loadQueue();
  }

  nextPage() {
    if (!this.canNext()) return;
    this.page.update(p => p + 1);
    this.loadQueue();
  }

  refresh() {
    if (!this.ready() || this.loading()) return;
    this.validationMessage.set('');
    this.loadHealth();
    this.loadQueue();
  }

  openNote(item: IncomingRecommendationItem) {
    // Pass exact composite identity (opNumber + opNoteId) without exposing raw UHID in URL.
    void this.router.navigate(['/single-note'], {
      queryParams: {
        opNumber: item.identity.opNumber,
        opNoteId: item.identity.opNoteId,
        from: 'multiple',
      },
    });
  }

  private buildQuery(): IncomingQueueQuery | null {
    const preset = this.preset();
    const search = this.searchQuery().trim() || undefined;
    const base: IncomingQueueQuery = {
      search,
      page: this.page(),
      pageSize: this.pageSize(),
    };
    if (preset === '1h') return { ...base, windowHours: 1 };
    if (preset === '5h') return { ...base, windowHours: 5 };
    if (preset === '24h') return { ...base, windowHours: 24 };

    const fromDate = new Date(this.customFrom());
    const toDate = new Date(this.customTo());
    if (!Number.isFinite(fromDate.getTime()) || !Number.isFinite(toDate.getTime()) || fromDate.getTime() > toDate.getTime()) {
      this.validationMessage.set('Start timestamp must be earlier than or equal to end timestamp.');
      return null;
    }
    return {
      ...base,
      from: fromDate.toISOString(),
      to: toDate.toISOString(),
    };
  }

  loadQueue() {
    if (!this.ready()) return;
    const query = this.buildQuery();
    if (!query) return;

    this.queueRequest?.unsubscribe();
    const currentRevision = ++this.revision;
    this.loading.set(true);
    this.errorMessage.set('');
    if (!this.hasLoadedOnce()) {
      this.viewState.set('loading');
    }

    this.queueRequest = this.api.incomingRecommendations(query).subscribe({
      next: (response: IncomingRecommendationsPage) => {
        if (this.destroyed || currentRevision !== this.revision) return;
        this.loading.set(false);
        this.stale.set(false);
        this.staleReason.set('');
        this.errorMessage.set('');
        this.items.set(response.items);
        this.totalCount.set(response.totalCount);
        this.totalPages.set(response.totalPages);
        this.page.set(response.page);
        this.activeFromUtc.set(response.fromUtc);
        this.activeToUtc.set(response.toUtc);
        this.lastRefreshedUtc.set(response.retrievedAtUtc);
        this.healthStatus.set(response.databaseStatus === 'Connected' ? 'Connected' : 'Unavailable');
        this.viewState.set(response.items.length > 0 ? 'ready' : 'empty');
      },
      error: (err: HttpErrorResponse) => {
        if (this.destroyed || currentRevision !== this.revision) return;
        this.loading.set(false);
        if (err.status === 401) {
          this.session.invalidateSession();
          return;
        }
        const code: string | undefined = err.error?.code;
        if (
          code === 'INCOMING_QUEUE_NOT_CONFIGURED' ||
          code === 'EHIS_SOURCE_NOT_VERIFIED' ||
          code === 'EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED' ||
          code === 'HOSPITAL_SOURCE_NOT_VERIFIED'
        ) {
          this.healthStatus.set('ConfigurationRequired');
          this.items.set([]);
          this.totalCount.set(0);
          this.totalPages.set(0);
          this.stale.set(false);
          this.viewState.set('configuration-missing');
          this.errorMessage.set(
            code === 'EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED' && err.error?.detail
              ? err.error.detail
              : 'The approved incoming-recommendations query is not configured.'
          );
          return;
        }

        const unavailable = err.status === 0 || err.status >= 500 || code === 'DATABASE_UNAVAILABLE';
        const message = unavailable
          ? 'Unable to retrieve recommendations. Please refresh or contact support.'
          : err.error?.detail || 'The incoming recommendations request could not be completed.';

        if (unavailable) {
          this.healthStatus.set('Unavailable');
        }

        if (this.hasLoadedOnce()) {
          // Preserve last successful refresh timestamp and show clear stale-data banner.
          this.stale.set(true);
          this.staleReason.set(message);
          this.viewState.set(this.items().length > 0 ? 'ready' : 'empty');
        } else {
          this.viewState.set(unavailable ? 'database-unavailable' : 'error');
          this.errorMessage.set(message);
        }
      },
    });
  }

  formatLocalTimestamp(isoUtc: string | null | undefined): string {
    if (!isoUtc) return '—';
    const parsed = new Date(isoUtc);
    if (!Number.isFinite(parsed.getTime())) return '—';
    return this.dateFormatter.format(parsed);
  }

  private toLocalInputValue(date: Date): string {
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
  }

  private clearSessionState() {
    this.queueRequest?.unsubscribe();
    this.healthRequest?.unsubscribe();
    this.sessionRequest?.unsubscribe();
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.revision++;
    this.ready.set(false);
    this.loading.set(false);
    this.items.set([]);
    this.totalCount.set(0);
    this.totalPages.set(0);
    this.lastRefreshedUtc.set(null);
    this.stale.set(false);
    this.staleReason.set('');
    this.healthStatus.set('Unavailable');
    this.viewState.set('session-ended');
    this.errorMessage.set('Your session has ended. Sign in again to continue.');
  }

  ngOnDestroy() {
    this.destroyed = true;
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.queueRequest?.unsubscribe();
    this.healthRequest?.unsubscribe();
    this.sessionRequest?.unsubscribe();
    this.sessionInvalidation?.unsubscribe();
  }
}
