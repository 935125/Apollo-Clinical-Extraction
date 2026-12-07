/**
 * In-memory filter state for the Multiple Notes incoming recommendations queue.
 * Preserves the clinician's time-window, search, and pagination preferences while
 * opening an individual note and returning to the queue — never writes to localStorage
 * or sessionStorage and resets immediately on session invalidation.
 */
import { Injectable, inject, signal } from '@angular/core';
import { EmrApi } from '../emr/emr-api';

export type TimeWindowPreset = '1h' | '5h' | '24h' | 'custom';

@Injectable({ providedIn: 'root' })
export class WorkspaceQueueState {
  private readonly session = inject(EmrApi, { optional: true });

  readonly preset = signal<TimeWindowPreset>('1h');
  readonly customFrom = signal('');
  readonly customTo = signal('');
  readonly search = signal('');
  readonly page = signal(1);
  readonly pageSize = signal(25);

  constructor() {
    this.session?.sessionInvalidated.subscribe(() => this.reset());
  }

  reset() {
    this.preset.set('1h');
    this.customFrom.set('');
    this.customTo.set('');
    this.search.set('');
    this.page.set(1);
    this.pageSize.set(25);
  }
}
