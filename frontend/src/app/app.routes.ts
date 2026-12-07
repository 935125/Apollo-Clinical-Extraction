/**
 * Top-level Angular route definitions.
 * Lazy-loads the single-screen ClinicalWorkspace as the default view and redirects unknown paths back to it.
 */
import { Routes } from '@angular/router';

/** Application route table. */
export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () =>
      import('./workspace/clinical-workspace').then((m) => m.ClinicalWorkspace),
  },
  // Catch-all fallback to prevent dead routes in the single-workspace shell.
  { path: '**', redirectTo: '' },
];
