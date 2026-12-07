import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors, HttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { afterEach, beforeEach, expect, it } from 'vitest';
import { EmrApi, sessionInterceptor } from './emr-api';

let api: EmrApi, http: HttpTestingController;
beforeEach(() => {
  TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([sessionInterceptor])), provideHttpClientTesting()] });
  api = TestBed.inject(EmrApi); http = TestBed.inject(HttpTestingController);
});
afterEach(() => http.verify());

it('does not restore a late session or patient cache after logout', async () => {
  const session = api.session(); const pending = http.expectOne('/api/v1/emr/auth/me');
  api.invalidateSession(); pending.flush({ id: 'previous', role: 'Doctor' });
  expect(await session).toBeNull(); expect(api.doctor()).toBeNull();
  const encounters = api.encounters(); const records = http.expectOne('/api/v1/emr/encounters');
  api.invalidateSession(); records.flush([{ id: 'previous-patient' }]);
  expect(await encounters).toEqual([]); expect(api.encountersCache()).toEqual([]);
});

it('clears clinical session state immediately even if logout fails', async () => {
  api.acceptDoctor({ id: 'first', login: 'synthetic', displayName: 'Synthetic', role: 'Doctor' });
  const logout = api.logout(); const failure = expect(logout).rejects.toBeDefined();
  expect(api.doctor()).toBeNull();
  http.expectOne('/api/v1/emr/auth/logout').flush({}, { status: 503, statusText: 'unavailable' });
  await failure;
});

it('invalidates a current 401 but ignores an older user request after a subject switch', () => {
  const client = TestBed.inject(HttpClient);
  api.acceptDoctor({ id: 'first', login: 'synthetic', displayName: 'Synthetic', role: 'Doctor' });
  client.get('/api/previous').subscribe({ error: () => {} }); const old = http.expectOne('/api/previous');
  api.acceptDoctor({ id: 'second', login: 'synthetic', displayName: 'Synthetic', role: 'Doctor' });
  old.flush({}, { status: 401, statusText: 'expired' }); expect(api.doctor()?.id).toBe('second');
  client.get('/api/current').subscribe({ error: () => {} });
  http.expectOne('/api/current').flush({}, { status: 401, statusText: 'expired' }); expect(api.doctor()).toBeNull();
});
