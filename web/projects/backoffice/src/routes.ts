import { Routes } from '@angular/router';
import { LoginPage, requireRole } from '@oms/shared';

const staff = [requireRole('BackOffice')];

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: 'login', title: 'Sign in', component: LoginPage, data: { role: 'BackOffice', heading: 'Back office sign in', home: '/dashboard' } },
  { path: 'dashboard', title: 'Dashboard · OMS', canActivate: staff, loadComponent: () => import('./pages/dashboard').then((m) => m.DashboardPage) },
  { path: 'kyc', title: 'KYC review · OMS', canActivate: staff, loadComponent: () => import('./pages/kyc').then((m) => m.KycPage) },
  { path: 'customers', title: 'Customers · OMS', canActivate: staff, loadComponent: () => import('./pages/customers').then((m) => m.CustomersPage) },
  { path: 'orders', title: 'Fund orders · OMS', canActivate: staff, loadComponent: () => import('./pages/orders').then((m) => m.OrdersPage) },
  { path: 'cash', title: 'Cash requests · OMS', canActivate: staff, loadComponent: () => import('./pages/cash').then((m) => m.CashPage) },
  { path: 'funds', title: 'Funds · OMS', canActivate: staff, loadComponent: () => import('./pages/funds').then((m) => m.FundsPage) },
  { path: 'jobs', title: 'Batch jobs · OMS', canActivate: staff, loadComponent: () => import('./pages/jobs').then((m) => m.JobsPage) },
  { path: 'chat', title: 'Chat requests · OMS', canActivate: staff, loadComponent: () => import('./pages/chat-tickets').then((m) => m.ChatTicketsPage) },
  { path: 'sms', title: 'SMS log · OMS', canActivate: staff, loadComponent: () => import('./pages/sms').then((m) => m.SmsPage) },
  { path: '**', redirectTo: 'dashboard' },
];
