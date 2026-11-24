import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: 'dashboard', title: 'Dashboard · OMS', loadComponent: () => import('./pages/dashboard').then((m) => m.Dashboard) },
  { path: 'orders', title: 'Orders · OMS', loadComponent: () => import('./pages/orders-list').then((m) => m.OrdersList) },
  { path: 'orders/new', title: 'New order · OMS', loadComponent: () => import('./pages/order-create').then((m) => m.OrderCreate) },
  { path: 'orders/:id', title: 'Order · OMS', loadComponent: () => import('./pages/order-detail').then((m) => m.OrderDetail) },
  { path: 'products', title: 'Products · OMS', loadComponent: () => import('./pages/products').then((m) => m.Products) },
  { path: 'customers', title: 'Customers · OMS', loadComponent: () => import('./pages/customers').then((m) => m.Customers) },
  { path: '**', redirectTo: 'dashboard' },
];
