import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./features/tracking-map/tracking-map.page').then(m => m.TrackingMapPageComponent)
  },
  {
    path: '**',
    redirectTo: ''
  }
];
