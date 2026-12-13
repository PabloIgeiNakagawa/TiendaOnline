import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';

export const routes: Routes = [
  {
    path: 'sin-acceso',
    loadComponent: () => import('./paginas/sin-acceso/sin-acceso').then((m) => m.SinAcceso),
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./shell/shell').then((m) => m.Shell),
    children: [
      {
        path: '',
        title: 'Panel — Tesorería',
        loadComponent: () => import('./paginas/panel/panel').then((m) => m.Panel),
      },
      {
        path: 'libro',
        title: 'Libro mayor — Tesorería',
        loadComponent: () => import('./paginas/libro-mayor/libro-mayor').then((m) => m.LibroMayor),
      },
      {
        path: 'conciliacion',
        title: 'Conciliación — Tesorería',
        loadComponent: () =>
          import('./paginas/conciliacion/conciliacion').then((m) => m.Conciliacion),
      },
      {
        path: 'balance',
        title: 'Balance — Tesorería',
        loadComponent: () => import('./paginas/balance/balance').then((m) => m.BalancePagina),
      },
      { path: '**', redirectTo: '' },
    ],
  },
  { path: '**', redirectTo: '' },
];
