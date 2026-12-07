/**
 * Core OP EMR API client, session state holder, route guards, and CSRF/auth HTTP interceptor.
 * Coordinates doctor authentication, encounter/note CRUD, optimistic concurrency versions, and XSRF protection.
 */
import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Router, CanActivateFn, CanDeactivateFn } from '@angular/router';
import { firstValueFrom, catchError, throwError, Subject } from 'rxjs';

/** Authenticated clinician identity returned by `/api/v1/emr/auth/*`. */
export interface Doctor { id: string; login: string; displayName: string; role: string; }
/** Outpatient encounter summary with linked note and AI extraction statuses. */
export interface Encounter { id: string; reference: string; patientReference: string; encounterDate: string; context: string; noteId: string | null; version: number | null; noteStatus: string | null; extractionStatus: string | null; extractionId: string | null; }
/** Full outpatient clinical note record including optimistic concurrency version and extraction linkage. */
export interface ClinicalNote { id: string; encounterId: string; patientReference: string; encounterReference: string; encounterDate: string; context: string; text: string; version: number; status: string; updatedAt: string; signedAt: string | null; extractionStatus: string | null; extractionId: string | null; error: string | null; }
/** Immutable historical snapshot of a clinical note version with its SHA-256 content hash. */
export interface NoteVersion { version: number; sourceText: string; sourceHash: string; signedAt: string | null; createdAt: string; }
/** Maps an HTTP error response into a clinician-friendly error message without exposing raw payloads. */
export function apiError(error: unknown): string {
  const e = error as HttpErrorResponse;
  if (e.status === 0) return 'The clinical service is unavailable. Your text remains in this editor. Please try again.';
  if (e.status === 401) return 'Your session has expired. Sign in again to continue.';
  return e.error?.detail || 'The operation could not complete. Please reload the latest state and try again.';
}
/** Singleton service managing OP EMR authentication, CSRF tokens, encounters, and clinical note lifecycle calls. */
@Injectable({ providedIn: 'root' })
export class EmrApi {
  private http = inject(HttpClient);
  private base = '/api/v1/emr';
  /** Currently authenticated doctor, or null when unauthenticated or after a 401 session expiry. */
  readonly doctor = signal<Doctor | null>(null);
  /** Cached list of encounters from the most recent `encounters()` fetch. */
  readonly encountersCache = signal<Encounter[]>([]);
  private readonly invalidation = new Subject<void>();
  readonly sessionInvalidated = this.invalidation.asObservable();
  private sessionRevision = 0;
  get revision() { return this.sessionRevision; }
  invalidateSession() {
    this.sessionRevision++;
    this.doctor.set(null); this.encountersCache.set([]); this.sessionRequest = undefined;
    this.invalidation.next();
  }
  acceptDoctor(doctor: Doctor) {
    if (this.doctor() && this.doctor()!.id !== doctor.id) this.invalidateSession();
    this.doctor.set(doctor);
  }
  // Deduplicates concurrent `/auth/me` probes triggered by route guards and components.
  private sessionRequest?: Promise<Doctor | null>;
  /** Returns the cached doctor or queries `/auth/me` once to restore an existing cookie session. */
  async session(): Promise<Doctor | null> {
    if (this.doctor()) return this.doctor();
    if (this.sessionRequest) return this.sessionRequest;
    const revision = this.sessionRevision;
    const pending = firstValueFrom(this.http.get<Doctor>(this.base + '/auth/me'))
      .then(d => { if (revision !== this.sessionRevision) return null; this.acceptDoctor(d); return d; })
      .catch(() => null).finally(() => { if (this.sessionRequest === pending) this.sessionRequest = undefined; });
    return this.sessionRequest = pending;
  }
  /** Fetches a fresh antiforgery cookie (`XSRF-TOKEN`) from the backend for subsequent mutating requests. */
  async csrf() { await firstValueFrom(this.http.get(this.base + '/auth/csrf')); }
  /** Authenticates the clinician, primes CSRF cookies before and after login (token rotation), and updates session state. */
  async login(login: string, password: string) {
    this.invalidateSession(); const revision = this.sessionRevision;
    await this.csrf();
    const d = await firstValueFrom(this.http.post<Doctor>(this.base + '/auth/login', { login, password }));
    if (revision !== this.sessionRevision) throw new Error('The session changed during sign-in. Sign in again.');
    this.acceptDoctor(d); await this.csrf(); return d;
  }
  /** Terminates the server session and clears local doctor and encounter cache signals. */
  async logout() {
    const request = firstValueFrom(this.http.post(this.base + '/auth/logout', {}));
    this.invalidateSession();
    await request;
  }
  /** Loads encounters assigned to the current doctor and refreshes `encountersCache`. */
  async encounters() {
    const revision = this.sessionRevision;
    const list = await firstValueFrom(this.http.get<Encounter[]>(this.base + '/encounters'));
    if (revision !== this.sessionRevision) return [];
    this.encountersCache.set(list); return list;
  }
  /** Fetches a single encounter by ID. */
  encounter(id: string) { return firstValueFrom(this.http.get<Encounter>(this.base + '/encounters/' + id)); }
  /** Fetches a single clinical note and its current extraction status. */
  note(id: string) { return firstValueFrom(this.http.get<ClinicalNote>(this.base + '/notes/' + id)); }
  /** Retrieves immutable version snapshots for a clinical note. */
  versions(id: string) { return firstValueFrom(this.http.get<NoteVersion[]>(this.base + '/notes/' + id + '/versions')); }
  /** Creates an initial draft clinical note for the specified encounter. */
  create(encounter: string, text: string) { return firstValueFrom(this.http.post<ClinicalNote>(this.base + '/encounters/' + encounter + '/notes', { text })); }
  /** Saves draft edits using `expectedVersion` for optimistic concurrency control. */
  save(note: ClinicalNote, text: string) { return firstValueFrom(this.http.put<ClinicalNote>(this.base + '/notes/' + note.id, { text, expectedVersion: note.version })); }
  /** Creates a new editable draft version from an immutable signed note without altering historical versions. */
  correct(note: ClinicalNote) { return firstValueFrom(this.http.post<ClinicalNote>(this.base + '/notes/' + note.id + '/corrections', { text: note.text, expectedVersion: note.version })); }
  /** Finalizes and signs a draft note, triggering asynchronous clinical extraction on the backend. */
  sign(note: ClinicalNote) { return firstValueFrom(this.http.post<ClinicalNote>(this.base + '/notes/' + note.id + '/sign', { expectedVersion: note.version })); }
  /** Uploads a text-based PDF to replace an existing draft note's content (checked with `expectedVersion`). */
  upload(note: ClinicalNote, file: File) { const form = new FormData(); form.append('file', file); form.append('expectedVersion', String(note.version)); return firstValueFrom(this.http.post<ClinicalNote>(this.base + '/notes/' + note.id + '/pdf', form)); }
  /** Uploads a text-based PDF to create a new draft note on an encounter. */
  uploadNew(encounter: string, file: File) { const form = new FormData(); form.append('file', file); return firstValueFrom(this.http.post<ClinicalNote>(this.base + '/encounters/' + encounter + '/pdf', form)); }
}
/** Route guard requiring an active doctor session; redirects unauthenticated users to `/login`. */
export const doctorGuard: CanActivateFn = async () => {
  const api = inject(EmrApi), router = inject(Router);
  return await api.session() ? true : router.createUrlTree(['/login']);
};
/** Contract implemented by editor views to confirm navigation when unsaved changes exist. */
export interface UnsavedEditor { canLeave(): boolean; }
/** Deactivation guard delegating unsaved-changes confirmation to the active editor component. */
export const unsavedGuard: CanDeactivateFn<UnsavedEditor> = c => c.canLeave();
// Reads the double-submit CSRF cookie issued by `/api/v1/emr/auth/csrf`.
function getXsrfCookie(): string | null {
  if (typeof document === 'undefined') return null;
  const match = document.cookie.match(/(?:^|; )XSRF-TOKEN=([^;]*)/);
  return match ? decodeURIComponent(match[1]) : null;
}
/**
 * Functional HTTP interceptor that:
 * 1. Attaches `X-XSRF-TOKEN` from the `XSRF-TOKEN` cookie on mutating requests (non-GET/HEAD/OPTIONS).
 * 2. Clears the cached `doctor` session signal when a non-login endpoint responds with 401 Unauthorized.
 */
export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const api = inject(EmrApi);
  const revision = api.revision;
  const method = request.method.toUpperCase();
  if (!['GET', 'HEAD', 'OPTIONS'].includes(method) && !request.headers.has('X-XSRF-TOKEN')) {
    const token = getXsrfCookie();
    if (token) {
      request = request.clone({
        headers: request.headers.set('X-XSRF-TOKEN', token)
      });
    }
  }
  return next(request).pipe(catchError((error: HttpErrorResponse) => {
    if (error.status === 401 && revision === api.revision && api.doctor() && !request.url.endsWith('/auth/login') && !request.url.endsWith('/auth/dev-session')) {
      api.invalidateSession();
    }
    return throwError(() => error);
  }));
};
