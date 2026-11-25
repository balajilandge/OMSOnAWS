import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { APP_CONFIG, ApiService, Badge, Portfolio, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-portfolio',
  imports: [Badge, DatePipe, DecimalPipe, RouterLink],
  template: `
    <div class="page-head"><h1>Portfolio</h1><a class="btn primary" routerLink="/funds">Invest</a></div>

    @if (error()) {
      <div class="alert error">
        {{ error() }}
        @if (onboarding) { <br /><a [href]="onboarding + '/status'">Check your account-opening application</a> }
      </div>
    }

    @if (p(); as p) {
      <div class="tiles">
        <div class="tile"><span class="label">Total value</span><span class="value">{{ p.totalValue | number: '1.2-2' }}</span><span class="muted small">{{ p.currency }}</span></div>
        <div class="tile"><span class="label">Investments</span><span class="value">{{ p.holdingsValue | number: '1.2-2' }}</span></div>
        <div class="tile"><span class="label">Cash balance</span><span class="value">{{ p.cashBalance | number: '1.2-2' }}</span></div>
        <div class="tile"><span class="label">Available to invest</span><span class="value">{{ p.cashAvailable | number: '1.2-2' }}</span><a routerLink="/cash" class="small">Add cash</a></div>
      </div>

      <div class="card">
        <h2>Holdings</h2>
        <table>
          <thead><tr><th>Fund</th><th class="num">Units</th><th class="num">NAV</th><th>NAV date</th><th class="num">Value</th></tr></thead>
          <tbody>
            @for (h of p.holdings; track h.fundId) {
              <tr><td><strong>{{ h.fundCode }}</strong> {{ h.fundName }}</td><td class="num">{{ h.units | number: '1.4-4' }}</td>
                <td class="num">{{ h.nav | number: '1.4-4' }}</td><td>{{ h.navDate }}</td><td class="num">{{ h.marketValue | number: '1.2-2' }}</td></tr>
            } @empty { <tr><td colspan="5" class="muted">No holdings yet. <a routerLink="/funds">Browse funds</a></td></tr> }
          </tbody>
        </table>
      </div>

      <div class="card">
        <div class="card-head"><h2>Recent orders</h2><a routerLink="/orders">All orders</a></div>
        <table>
          <tbody>
            @for (o of p.recentOrders; track o.id) {
              <tr><td>{{ o.orderNumber }}</td><td><oms-badge [value]="o.side" /></td><td>{{ o.fundCode }}</td>
                <td class="num">{{ o.side === 'Buy' ? (o.amount | number: '1.2-2') : (o.units | number: '1.4-4') + ' units' }}</td>
                <td><oms-badge [value]="o.status" /></td><td class="muted small">{{ o.createdAt | date: 'short' }}</td></tr>
            } @empty { <tr><td class="muted">No orders yet.</td></tr> }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class PortfolioPage {
  protected readonly onboarding = inject(APP_CONFIG).apps?.onboarding;
  protected readonly p = signal<Portfolio | null>(null);
  protected readonly error = signal('');

  constructor() {
    inject(ApiService).portfolio().subscribe({ next: (p) => this.p.set(p), error: (e) => this.error.set(errorMessage(e)) });
  }
}
