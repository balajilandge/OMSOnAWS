import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../core/api.service';
import { OrderDetail as OrderDetailData, OrderStatus } from '../core/models';
import { StatusBadge } from './status-badge';

@Component({
  selector: 'app-order-detail',
  imports: [CurrencyPipe, DatePipe, RouterLink, StatusBadge],
  template: `
    <p><a routerLink="/orders">← Back to orders</a></p>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    @if (order(); as o) {
      <div class="page-head">
        <h1>{{ o.orderNumber }} <app-status-badge [status]="o.status" /></h1>
        <div class="actions">
          @for (s of nextStatuses(); track s) {
            <button class="btn" [class.danger]="s === 'Cancelled'" [class.primary]="s !== 'Cancelled'"
                    [disabled]="busy()" (click)="changeStatus(s)">
              {{ actionLabel(s) }}
            </button>
          }
        </div>
      </div>

      <section class="card grid-2">
        <div><span class="label">Customer</span><div>{{ o.customerName }}</div></div>
        <div><span class="label">Order date</span><div>{{ o.orderDate | date: 'medium' }}</div></div>
        <div><span class="label">Ship to</span><div>{{ o.shippingAddress || '—' }}</div></div>
        <div><span class="label">Last updated</span><div>{{ o.updatedAt ? (o.updatedAt | date: 'medium') : '—' }}</div></div>
        @if (o.notes) { <div class="span-2"><span class="label">Notes</span><div>{{ o.notes }}</div></div> }
      </section>

      <section class="card">
        <h2>Items</h2>
        <table>
          <thead><tr><th>SKU</th><th>Product</th><th class="num">Qty</th><th class="num">Unit price</th><th class="num">Line total</th></tr></thead>
          <tbody>
            @for (i of o.items; track i.id) {
              <tr>
                <td>{{ i.productSku }}</td><td>{{ i.productName }}</td>
                <td class="num">{{ i.quantity }}</td>
                <td class="num">{{ i.unitPrice | currency }}</td>
                <td class="num">{{ i.lineTotal | currency }}</td>
              </tr>
            }
          </tbody>
          <tfoot><tr><td colspan="4" class="num"><strong>Total</strong></td><td class="num"><strong>{{ o.totalAmount | currency }}</strong></td></tr></tfoot>
        </table>
      </section>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class OrderDetail {
  private readonly api = inject(ApiService);

  /** Bound from the :id route param. */
  readonly id = input.required<string>();

  protected readonly order = signal<OrderDetailData | null>(null);
  protected readonly nextStatuses = signal<OrderStatus[]>([]);
  protected readonly error = signal('');
  protected readonly busy = signal(false);

  constructor() {
    effect(() => this.load(Number(this.id())));
  }

  protected actionLabel(s: OrderStatus): string {
    return { Confirmed: 'Confirm', Shipped: 'Mark shipped', Delivered: 'Mark delivered', Cancelled: 'Cancel order', Pending: 'Reopen' }[s];
  }

  protected changeStatus(s: OrderStatus) {
    if (s === 'Cancelled' && !confirm('Cancel this order? Stock will be returned to inventory.')) return;
    this.busy.set(true);
    this.error.set('');
    this.api.updateOrderStatus(Number(this.id()), s).subscribe({
      next: (o) => { this.order.set(o); this.busy.set(false); this.loadNext(o.id); },
      error: (e) => { this.error.set(errorMessage(e)); this.busy.set(false); },
    });
  }

  private load(id: number) {
    this.api.order(id).subscribe({ next: (o) => this.order.set(o), error: (e) => this.error.set(errorMessage(e)) });
    this.loadNext(id);
  }

  private loadNext(id: number) {
    this.api.nextStatuses(id).subscribe({ next: (s) => this.nextStatuses.set(s) });
  }
}
