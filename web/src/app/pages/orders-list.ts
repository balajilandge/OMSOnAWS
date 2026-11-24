import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../core/api.service';
import { ORDER_STATUSES, OrderStatus, OrderSummary } from '../core/models';
import { StatusBadge } from './status-badge';

@Component({
  selector: 'app-orders-list',
  imports: [CurrencyPipe, DatePipe, FormsModule, RouterLink, StatusBadge],
  template: `
    <div class="page-head">
      <h1>Orders</h1>
      <a class="btn primary" routerLink="/orders/new">+ New order</a>
    </div>

    <form class="filters" (ngSubmit)="applyFilters()">
      <input name="search" placeholder="Search order # or customer" [(ngModel)]="searchText" />
      <select name="status" [(ngModel)]="statusFilter" (ngModelChange)="applyFilters()">
        <option value="">All statuses</option>
        @for (s of statuses; track s) { <option [value]="s">{{ s }}</option> }
      </select>
      <button class="btn" type="submit">Search</button>
    </form>

    @if (error()) { <div class="alert error">{{ error() }}</div> }

    <div class="card">
      <table>
        <thead>
          <tr><th>Order</th><th>Customer</th><th>Date</th><th>Status</th><th class="num">Items</th><th class="num">Total</th></tr>
        </thead>
        <tbody>
          @for (o of orders(); track o.id) {
            <tr>
              <td><a [routerLink]="['/orders', o.id]">{{ o.orderNumber }}</a></td>
              <td>{{ o.customerName }}</td>
              <td>{{ o.orderDate | date: 'medium' }}</td>
              <td><app-status-badge [status]="o.status" /></td>
              <td class="num">{{ o.itemCount }}</td>
              <td class="num">{{ o.totalAmount | currency }}</td>
            </tr>
          } @empty {
            <tr><td colspan="6" class="muted">{{ loading() ? 'Loading…' : 'No orders match.' }}</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class OrdersList {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  /** Bound from the ?status= and ?search= query params. */
  readonly status = input<string>();
  readonly search = input<string>();

  protected readonly statuses = ORDER_STATUSES;
  protected readonly orders = signal<OrderSummary[]>([]);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected statusFilter: OrderStatus | '' = '';
  protected searchText = '';

  constructor() {
    effect(() => {
      this.statusFilter = (this.status() as OrderStatus) ?? '';
      this.searchText = this.search() ?? '';
      this.load();
    });
  }

  applyFilters() {
    this.router.navigate([], {
      queryParams: { status: this.statusFilter || null, search: this.searchText || null },
    });
  }

  private load() {
    this.loading.set(true);
    this.error.set('');
    this.api.orders({ status: this.statusFilter, search: this.searchText }).subscribe({
      next: (o) => { this.orders.set(o); this.loading.set(false); },
      error: (e) => { this.error.set(errorMessage(e)); this.loading.set(false); },
    });
  }
}
