import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { ApiService, Badge, FundOrder, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-orders',
  imports: [Badge, DatePipe, DecimalPipe],
  template: `
    <div class="page-head"><h1>Orders</h1><button class="btn" (click)="load()">Refresh</button></div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>Order</th><th>Side</th><th>Fund</th><th class="num">Amount</th><th class="num">Units</th><th class="num">NAV</th><th>Status</th><th>Placed</th><th></th></tr></thead>
        <tbody>
          @for (o of orders(); track o.id) {
            <tr>
              <td>{{ o.orderNumber }}</td><td><oms-badge [value]="o.side" /></td><td>{{ o.fundCode }}</td>
              <td class="num">{{ o.amount | number: '1.2-2' }}</td><td class="num">{{ o.units | number: '1.4-4' }}</td>
              <td class="num">{{ o.nav | number: '1.4-4' }}</td><td><oms-badge [value]="o.status" [label]="o.status === 'AwaitingCash' ? 'Awaiting cash' : ''" />@if (o.statusReason) { <div class="small muted">{{ o.statusReason }}</div> }
                @if (o.saga === 'CapturingCash' || o.saga === 'CreditingCash') { <div class="small muted">Settling cash…</div> }</td>
              <td class="small">{{ o.createdAt | date: 'short' }}</td>
              <td class="row-actions">@if (o.status === 'Pending' || o.status === 'AwaitingCash') { <button class="btn link danger" (click)="cancel(o)">Cancel</button> }</td>
            </tr>
          } @empty { <tr><td colspan="9" class="muted">No orders yet.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class OrdersPage {
  private readonly api = inject(ApiService);
  protected readonly orders = signal<FundOrder[]>([]);
  protected readonly error = signal('');

  constructor() { this.load(); }

  private refreshes = 0;

  load() {
    this.api.myOrders().subscribe({
      next: (o) => {
        this.orders.set(o);
        // Buy orders are confirmed by the Cash service within seconds; refresh a few times while any is waiting.
        const waiting = o.some((x) => x.status === 'AwaitingCash' || x.saga === 'CapturingCash' || x.saga === 'CreditingCash');
        if (waiting && this.refreshes++ < 5) setTimeout(() => this.load(), 2000);
      },
      error: (e) => this.error.set(errorMessage(e)),
    });
  }

  cancel(o: FundOrder) {
    this.error.set('');
    this.api.cancelOrder(o.id).subscribe({ next: () => this.load(), error: (e) => this.error.set(errorMessage(e)) });
  }
}
