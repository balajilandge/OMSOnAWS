import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../core/api.service';
import { Dashboard as DashboardData, ORDER_STATUSES } from '../core/models';
import { StatusBadge } from './status-badge';

@Component({
  selector: 'app-dashboard',
  imports: [CurrencyPipe, DatePipe, RouterLink, StatusBadge],
  template: `
    <h1>Dashboard</h1>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    @if (data(); as d) {
      <section class="tiles">
        <div class="tile"><span class="label">Total orders</span><span class="value">{{ d.totalOrders }}</span></div>
        <div class="tile"><span class="label">Pending</span><span class="value">{{ d.pendingOrders }}</span></div>
        <div class="tile"><span class="label">Revenue (excl. cancelled)</span><span class="value">{{ d.totalRevenue | currency }}</span></div>
        <div class="tile"><span class="label">Customers</span><span class="value">{{ d.customers }}</span></div>
        <div class="tile"><span class="label">Products</span><span class="value">{{ d.products }}</span></div>
        <div class="tile" [class.warn]="d.lowStockProducts > 0">
          <span class="label">Low stock (&lt; 10)</span><span class="value">{{ d.lowStockProducts }}</span>
        </div>
      </section>

      <section class="card">
        <h2>Orders by status</h2>
        <div class="status-row">
          @for (s of statuses; track s) {
            <a class="status-chip" routerLink="/orders" [queryParams]="{ status: s }">
              <app-status-badge [status]="s" /> <strong>{{ d.ordersByStatus[s] }}</strong>
            </a>
          }
        </div>
      </section>

      <section class="card">
        <div class="card-head"><h2>Recent orders</h2><a routerLink="/orders">View all</a></div>
        <table>
          <thead><tr><th>Order</th><th>Customer</th><th>Date</th><th>Status</th><th class="num">Total</th></tr></thead>
          <tbody>
            @for (o of d.recentOrders; track o.id) {
              <tr>
                <td><a [routerLink]="['/orders', o.id]">{{ o.orderNumber }}</a></td>
                <td>{{ o.customerName }}</td>
                <td>{{ o.orderDate | date: 'medium' }}</td>
                <td><app-status-badge [status]="o.status" /></td>
                <td class="num">{{ o.totalAmount | currency }}</td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">No orders yet.</td></tr>
            }
          </tbody>
        </table>
      </section>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class Dashboard {
  private readonly api = inject(ApiService);
  protected readonly statuses = ORDER_STATUSES;
  protected readonly data = signal<DashboardData | null>(null);
  protected readonly error = signal('');

  constructor() {
    this.api.dashboard().subscribe({ next: (d) => this.data.set(d), error: (e) => this.error.set(errorMessage(e)) });
  }
}
