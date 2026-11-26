import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, Badge, FundOrder, FundOrderStatus, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-orders',
  imports: [Badge, DatePipe, DecimalPipe, FormsModule],
  template: `
    <h1>Fund orders</h1>
    <form class="filters" (ngSubmit)="load()">
      <select name="status" [(ngModel)]="status" (ngModelChange)="load()" style="max-width:180px">
        <option value="">All statuses</option><option value="AwaitingCash">Awaiting cash</option><option value="Pending">Pending</option><option value="Executed">Executed</option><option value="Cancelled">Cancelled</option><option value="Rejected">Rejected</option>
      </select>
      <input name="search" placeholder="Customer or fund" [(ngModel)]="search" />
      <button class="btn" type="submit">Search</button>
    </form>
    <p class="muted small">Buy orders wait for the Cash service to reserve the amount (Awaiting cash). Pending orders are executed at the next NAV by the APX sync batch job.</p>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>Order</th><th>Customer</th><th>Side</th><th>Fund</th><th class="num">Amount</th><th class="num">Units</th><th class="num">NAV</th><th>Status</th><th>Placed</th><th>Executed</th></tr></thead>
        <tbody>
          @for (o of orders(); track o.id) {
            <tr><td>{{ o.orderNumber }}</td><td>{{ o.customerName }}</td><td><oms-badge [value]="o.side" /></td><td>{{ o.fundCode }}</td>
              <td class="num">{{ o.amount | number: '1.2-2' }}</td><td class="num">{{ o.units | number: '1.4-4' }}</td><td class="num">{{ o.nav | number: '1.4-4' }}</td>
              <td><oms-badge [value]="o.status" />@if (o.statusReason) { <div class="small muted">{{ o.statusReason }}</div> }</td><td class="small">{{ o.createdAt | date: 'short' }}</td><td class="small">{{ o.executedAt | date: 'short' }}</td></tr>
          } @empty { <tr><td colspan="10" class="muted">No orders.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class OrdersPage {
  private readonly api = inject(ApiService);
  protected readonly orders = signal<FundOrder[]>([]);
  protected readonly error = signal('');
  protected status: FundOrderStatus | '' = '';
  protected search = '';

  constructor() { this.load(); }

  load() {
    this.api.allOrders({ status: this.status, search: this.search }).subscribe({
      next: (o) => this.orders.set(o), error: (e) => this.error.set(errorMessage(e)),
    });
  }
}
