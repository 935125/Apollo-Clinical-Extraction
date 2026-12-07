/**
 * Top-level Angular route definitions.
 * Default route ('/') opens the Single Note ClinicalWorkspace with an inline right-aligned
 * Single | Multiple header toggle. '/multiple-notes' serves the incoming recommendations queue.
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
  {
    path: 'single-note',
    loadComponent: () =>
      import('./workspace/clinical-workspace').then((m) => m.ClinicalWorkspace),
  },
  {
    path: 'multiple-notes',
    loadComponent: () =>
      import('./workspace/incoming-recommendations').then((m) => m.IncomingRecommendations),
  },
  // Catch-all fallback to prevent dead routes in the workspace shell.
  { path: '**', redirectTo: '' },
];
