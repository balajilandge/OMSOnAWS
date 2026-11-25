import { Routes } from '@angular/router';
import { LoginPage, requireRole } from '@oms/shared';

export const routes: Routes = [
  { path: '', title: 'Open an account · Alpha Invest', loadComponent: () => import('./pages/register').then((m) => m.Register) },
  {
    path: 'login', title: 'Continue your application', component: LoginPage,
    data: { role: 'Customer', heading: 'Continue your application', home: '/kyc', registerLink: '/' },
  },
  { path: 'kyc', title: 'Your details · Alpha Invest', canActivate: [requireRole('Customer')], loadComponent: () => import('./pages/kyc-form').then((m) => m.KycForm) },
  { path: 'status', title: 'Application status · Alpha Invest', canActivate: [requireRole('Customer')], loadComponent: () => import('./pages/kyc-status').then((m) => m.KycStatusPage) },
  { path: '**', redirectTo: '' },
];
