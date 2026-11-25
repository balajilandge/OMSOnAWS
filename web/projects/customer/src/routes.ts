import { Routes } from '@angular/router';
import { LoginPage, requireRole } from '@oms/shared';

const customer = [requireRole('Customer')];

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'portfolio' },
  { path: 'login', title: 'Sign in · Alpha Invest', component: LoginPage, data: { role: 'Customer', heading: 'Sign in to Alpha Invest', home: '/portfolio' } },
  { path: 'portfolio', title: 'Portfolio · Alpha Invest', canActivate: customer, loadComponent: () => import('./pages/portfolio').then((m) => m.PortfolioPage) },
  { path: 'funds', title: 'Funds · Alpha Invest', canActivate: customer, loadComponent: () => import('./pages/funds').then((m) => m.FundsPage) },
  { path: 'orders', title: 'Orders · Alpha Invest', canActivate: customer, loadComponent: () => import('./pages/orders').then((m) => m.OrdersPage) },
  { path: 'cash', title: 'Cash · Alpha Invest', canActivate: customer, loadComponent: () => import('./pages/cash').then((m) => m.CashPage) },
  { path: '**', redirectTo: 'portfolio' },
];
