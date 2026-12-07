import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { IncomingRecommendations } from './incoming-recommendations';
import { IncomingRecommendationsPage } from './workspace-api';
import { WorkspaceQueueState } from './workspace-queue-state';
import { EmrApi } from '../emr/emr-api';

const base = '/api/v1/emr/clinical-workspace';

function samplePage(overrides: Partial<IncomingRecommendationsPage> = {}): IncomingRecommendationsPage {
  return {
    items: [
      {
        identity: { sourceSystem: 'ehis.opemrnotes_nlp', opNumber: 'SYN-OP-20', opNoteId: '102' },
        maskedUhid: '••••••••',
        opNumber: 'SYN-OP-20',
        encounterId: '102',
        notePreview: 'Start atorvastatin 20 mg HS.',
        receivedAtUtc: '2026-12-07T09:45:00Z',
      },
      {
        identity: { sourceSystem: 'ehis.opemrnotes_nlp', opNumber: 'SYN-OP-20', opNoteId: '101' },
        maskedUhid: '••••••••',
        opNumber: 'SYN-OP-20',
        encounterId: '101',
        notePreview: 'Continue metformin 500 mg BD.',
        receivedAtUtc: '2026-12-07T09:20:00Z',
      },
    ],
    page: 1,
    pageSize: 25,
    totalCount: 2,
    totalPages: 1,
    fromUtc: '2026-12-07T09:00:00Z',
    toUtc: '2026-12-07T10:00:00Z',
    retrievedAtUtc: '2026-12-07T10:00:05Z',
    sourceSystem: 'ehis.opemrnotes_nlp',
    databaseStatus: 'Connected',
    limit: 25,
    offset: 0,
    windowHours: 1,
    ...overrides,
  };
}

describe('Multiple Notes incoming recommendations queue', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<IncomingRecommendations>;
  let component: IncomingRecommendations;
  let router: Router;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [IncomingRecommendations],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(WorkspaceQueueState).reset();
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    fixture = TestBed.createComponent(IncomingRecommendations);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    fixture.destroy();
    http.verify();
  });

  function bootstrap(page: IncomingRecommendationsPage | null = samplePage(), healthStatus: 'Connected' | 'ConfigurationRequired' | 'Unavailable' = 'Connected') {
    fixture.detectChanges();
    http.expectOne('/api/v1/emr/auth/me').flush({ id: 'doc', role: 'Doctor' });
    http.expectOne('/api/v1/emr/auth/csrf').flush({ token: 'synthetic' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Loading incoming recommendations...');

    http.expectOne(base + '/source-health').flush({
      status: healthStatus,
      sourceKind: 'EhisProcedure',
      queueConfigured: healthStatus === 'Connected',
      checkedAtUtc: '2026-12-07T10:00:00Z',
      detail: 'Status detail',
    });

    const queueReq = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(queueReq.request.params.get('windowHours')).toBe('1');
    expect(queueReq.request.params.get('page')).toBe('1');
    expect(queueReq.request.params.get('pageSize')).toBe('25');
    if (page) {
      queueReq.flush(page);
      fixture.detectChanges();
    }
    return queueReq;
  }

  it('loads default Last 1 hour queue, displays masked UHID, note IDs, local timestamps, and DB connected status', () => {
    bootstrap();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.db-status')?.textContent).toContain('Database Connected');
    expect(el.querySelector('[data-testid="last-refreshed"]')?.textContent).toContain('Last refreshed:');
    expect(el.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(el.textContent).toContain('SYN-OP-20');
    expect(el.textContent).toContain('Note 102');
    expect(el.textContent).toContain('Note 101');
    expect(el.textContent).toContain('••••••••');
    expect(el.textContent).toContain('Start atorvastatin 20 mg HS.');
    // Table accessibility: 6 explicit columns and aria-labeled Open buttons
    expect([...el.querySelectorAll('thead th')].map(th => th.textContent?.trim())).toEqual([
      'UHID / Patient ID',
      'OP Number',
      'Note ID',
      'Clinical Note Preview',
      'Received',
      'Action',
    ]);
    const openButtons = [...el.querySelectorAll<HTMLButtonElement>('.open-button')];
    expect(openButtons[0].getAttribute('aria-label')).toContain('102');
    expect(openButtons[1].getAttribute('aria-label')).toContain('101');
  });

  it('switches time-window presets (5h, 24h, custom) and validates start > end on custom range', () => {
    bootstrap();
    component.selectPreset('5h');
    const r5 = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(r5.request.params.get('windowHours')).toBe('5');
    r5.flush(samplePage({ windowHours: 5 }));

    component.selectPreset('24h');
    const r24 = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(r24.request.params.get('windowHours')).toBe('24');
    r24.flush(samplePage({ windowHours: 24 }));

    component.selectPreset('custom');
    component.customFrom.set('2026-12-07T15:00');
    component.customTo.set('2026-12-07T14:00');
    component.applyCustomRange();
    fixture.detectChanges();
    expect(component.validationMessage()).toContain('earlier than or equal');
    http.expectNone(r => r.url === base + '/incoming-recommendations');

    component.customFrom.set('2026-12-07T12:00');
    component.customTo.set('2026-12-07T14:00');
    component.applyCustomRange();
    const rCustom = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(rCustom.request.params.get('from')).toBeTruthy();
    expect(rCustom.request.params.get('to')).toBeTruthy();
    expect(rCustom.request.params.has('windowHours')).toBe(false);
    rCustom.flush(samplePage({ windowHours: null }));
  });

  it('executes backend search, resets page, and preserves filters on Refresh', () => {
    bootstrap();
    component.page.set(2);
    component.searchQuery.set('atorvastatin');
    component.submitSearch();
    const sReq = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(sReq.request.params.get('search')).toBe('atorvastatin');
    expect(sReq.request.params.get('page')).toBe('1');
    sReq.flush(samplePage({ totalCount: 1, items: [samplePage().items[0]] }));

    component.refresh();
    http.expectOne(base + '/source-health').flush({
      status: 'Connected', sourceKind: 'EhisProcedure', queueConfigured: true, checkedAtUtc: '2026-12-07T10:05:00Z', detail: 'OK',
    });
    const refReq = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(refReq.request.params.get('search')).toBe('atorvastatin');
    expect(refReq.request.params.get('windowHours')).toBe('1');
    refReq.flush(samplePage({ retrievedAtUtc: '2026-12-07T10:05:05Z' }));
    expect(component.lastRefreshedUtc()).toBe('2026-12-07T10:05:05Z');
  });

  it('renders empty state when zero records match', () => {
    bootstrap(samplePage({ items: [], totalCount: 0, totalPages: 0 }));
    expect(fixture.nativeElement.textContent).toContain('No recommendations received during this time window.');
  });

  it('renders configuration-missing state when list procedure or timestamp timezone is not configured', () => {
    const req = bootstrap(null, 'ConfigurationRequired');
    req.flush({ code: 'INCOMING_QUEUE_NOT_CONFIGURED', detail: 'The approved incoming-recommendations query is not configured.' }, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('The approved incoming-recommendations query is not configured.');
    expect(component.healthStatus()).toBe('ConfigurationRequired');

    component.refresh();
    http.expectOne(base + '/source-health').flush({
      status: 'ConfigurationRequired', sourceKind: 'EhisProcedure', queueConfigured: false, checkedAtUtc: '2026-12-07T10:02:00Z', detail: 'Timezone unverified',
    });
    http.expectOne(r => r.url === base + '/incoming-recommendations').flush(
      { code: 'EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED', detail: 'EHIS createddate has no time zone; DBA confirmation required.' },
      { status: 503, statusText: 'Unavailable' }
    );
    fixture.detectChanges();
    expect(component.viewState()).toBe('configuration-missing');
    expect(component.errorMessage()).toContain('createddate has no time zone');
  });

  it('renders database-unavailable state on initial failure and stale banner on subsequent refresh failure', () => {
    const req = bootstrap(null, 'Unavailable');
    req.flush({ code: 'DATABASE_UNAVAILABLE', detail: 'Unable to retrieve recommendations. Please refresh or contact support.' }, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unable to retrieve recommendations. Please refresh or contact support.');

    // Recover on retry
    component.refresh();
    http.expectOne(base + '/source-health').flush({
      status: 'Connected', sourceKind: 'EhisProcedure', queueConfigured: true, checkedAtUtc: '2026-12-07T10:01:00Z', detail: 'OK',
    });
    http.expectOne(r => r.url === base + '/incoming-recommendations').flush(samplePage());
    fixture.detectChanges();
    expect(component.stale()).toBe(false);

    // Fail subsequent refresh -> preserves last refreshed timestamp and shows stale banner
    component.refresh();
    http.expectOne(base + '/source-health').flush({}, { status: 503, statusText: 'Down' });
    http.expectOne(r => r.url === base + '/incoming-recommendations').flush({ code: 'DATABASE_UNAVAILABLE' }, { status: 503, statusText: 'Down' });
    fixture.detectChanges();
    expect(component.stale()).toBe(true);
    expect(component.lastRefreshedUtc()).toBe('2026-12-07T10:00:05Z');
    expect(fixture.nativeElement.querySelector('[data-testid="stale-banner"]')?.textContent).toContain('Showing previous results');
  });

  it('handles pagination controls and page-size changes', () => {
    bootstrap(samplePage({ page: 1, pageSize: 25, totalCount: 60, totalPages: 3 }));
    expect(component.canPrevious()).toBe(false);
    expect(component.canNext()).toBe(true);

    component.nextPage();
    const p2 = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(p2.request.params.get('page')).toBe('2');
    p2.flush(samplePage({ page: 2, pageSize: 25, totalCount: 60, totalPages: 3 }));
    expect(component.canPrevious()).toBe(true);

    component.previousPage();
    const p1 = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(p1.request.params.get('page')).toBe('1');
    p1.flush(samplePage({ page: 1, pageSize: 25, totalCount: 60, totalPages: 3 }));

    component.changePageSize(50);
    const ps = http.expectOne(r => r.url === base + '/incoming-recommendations');
    expect(ps.request.params.get('pageSize')).toBe('50');
    ps.flush(samplePage({ page: 1, pageSize: 50, totalCount: 60, totalPages: 2 }));
  });

  it('opens the exact selected note identity without raw UHID in route params and clears DOM on session invalidation', () => {
    bootstrap();
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const secondOpen = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('.open-button')[1];
    secondOpen.click();
    expect(navSpy).toHaveBeenCalledWith(['/single-note'], {
      queryParams: { opNumber: 'SYN-OP-20', opNoteId: '101', from: 'multiple' },
    });

    TestBed.inject(EmrApi).invalidateSession();
    fixture.detectChanges();
    expect(component.items()).toEqual([]);
    expect(fixture.nativeElement.textContent).not.toContain('Start atorvastatin 20 mg HS.');
    expect(fixture.nativeElement.textContent).toContain('Your session has ended.');
  });
});
