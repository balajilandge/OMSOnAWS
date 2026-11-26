import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, Badge, FundOrder, FundOrderStatus, OrderSaga, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-orders',
  imports: [Badge, DatePipe, DecimalPipe, FormsModule],
  template: `
    <h1>Fund orders</h1>
    <form class="filters" (ngSubmit)="load()">
      <select name="status" [(ngModel)]="status" (ngModelChange)="load()" style="max-width:180px">
        <option value="">All statuses</option><option value="AwaitingCash">Awaiting cash</option><option value="Pending">Pending</option><option value="Executed">Executed</option><option value="Cancelled">Cancelled</option><option value="Rejected">Rejected</option><option value="Failed">Failed</option>
      </select>
      <input name="search" placeholder="Customer or fund" [(ngModel)]="search" />
      <button class="btn" type="submit">Search</button>
    </form>
    <p class="muted small">Each order runs a saga with the Cash service: buy orders reserve cash (Awaiting cash), APX sync executes Pending orders at the next NAV,
      then the cash is debited (buy) or credited (sell). Click an order number to see its saga steps.</p>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>Order</th><th>Customer</th><th>Side</th><th>Fund</th><th class="num">Amount</th><th class="num">Units</th><th class="num">NAV</th><th>Status</th><th>Saga</th><th>Placed</th><th>Executed</th></tr></thead>
        <tbody>
          @for (o of orders(); track o.id) {
            <tr><td><button class="btn link" (click)="showSaga(o)">{{ o.orderNumber }}</button></td><td>{{ o.customerName }}</td><td><oms-badge [value]="o.side" /></td><td>{{ o.fundCode }}</td>
              <td class="num">{{ o.amount | number: '1.2-2' }}</td><td class="num">{{ o.units | number: '1.4-4' }}</td><td class="num">{{ o.nav | number: '1.4-4' }}</td>
              <td><oms-badge [value]="o.status" />@if (o.statusReason) { <div class="small muted">{{ o.statusReason }}</div> }</td>
              <td>@if (o.saga) { <oms-badge [value]="o.saga" /> }</td><td class="small">{{ o.createdAt | date: 'short' }}</td><td class="small">{{ o.executedAt | date: 'short' }}</td></tr>
          } @empty { <tr><td colspan="11" class="muted">No orders.</td></tr> }
        </tbody>
      </table>
    </div>

    @if (saga(); as s) {
      <div class="card">
        <div class="card-head">
          <h2>Saga · {{ s.orderNumber }} <oms-badge [value]="s.state" /></h2>
          <button class="btn" (click)="saga.set(null)">Close</button>
        </div>
        <p class="small muted">{{ s.side }} {{ s.amount | number: '1.2-2' }} · started {{ s.createdAt | date: 'medium' }}
          @if (s.deadlineAt) { · waiting for the Cash service until {{ s.deadlineAt | date: 'mediumTime' }} (re-sent {{ s.attempts }}×) }
          @if (s.lastError) { · last error: {{ s.lastError }} }</p>
        <table>
          <thead><tr><th>Time</th><th>Step</th><th>Detail</th></tr></thead>
          <tbody>
            @for (st of s.steps; track $index) {
              <tr><td class="small">{{ st.at | date: 'mediumTime' }}</td><td><strong>{{ st.step }}</strong></td><td class="small">{{ st.detail }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class OrdersPage {
  private readonly api = inject(ApiService);
  protected readonly orders = signal<FundOrder[]>([]);
  protected readonly error = signal('');
  protected readonly saga = signal<OrderSaga | null>(null);
  protected status: FundOrderStatus | '' = '';
  protected search = '';

  constructor() { this.load(); }

  load() {
    this.api.allOrders({ status: this.status, search: this.search }).subscribe({
      next: (o) => this.orders.set(o), error: (e) => this.error.set(errorMessage(e)),
    });
  }

  showSaga(o: FundOrder) {
    this.api.orderSaga(o.id).subscribe({ next: (s) => this.saga.set(s), error: (e) => this.error.set(errorMessage(e)) });
  }
}
