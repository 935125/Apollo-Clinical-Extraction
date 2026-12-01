import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () =>
      import('./workspace/clinical-workspace').then((m) => m.ClinicalWorkspace),
  },
  { path: '**', redirectTo: '' },
];
