import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, BackOfficeDashboard, Badge, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-dashboard',
  imports: [Badge, DatePipe, DecimalPipe, RouterLink],
  template: `
    <div class="page-head"><h1>Dashboard</h1><button class="btn" (click)="load()">Refresh</button></div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    @if (d(); as d) {
      <div class="tiles">
        <a class="tile" routerLink="/customers"><span class="label">Customers</span><span class="value">{{ d.customers }}</span></a>
        <a class="tile" routerLink="/kyc" [class.warn]="d.kycPending > 0"><span class="label">KYC to review</span><span class="value">{{ d.kycPending }}</span></a>
        <a class="tile" routerLink="/orders" [class.warn]="d.ordersPending > 0"><span class="label">Orders pending</span><span class="value">{{ d.ordersPending }}</span></a>
        <a class="tile" routerLink="/orders" [class.warn]="d.sagasNeedingAttention > 0"><span class="label">Settlements needing attention</span><span class="value">{{ d.sagasNeedingAttention }}</span></a>
        <a class="tile" routerLink="/cash"><span class="label">Deposits pending</span><span class="value">{{ d.depositsPending }}</span></a>
        <a class="tile" routerLink="/cash"><span class="label">Withdrawals pending</span><span class="value">{{ d.withdrawalsPending }}</span></a>
        <div class="tile"><span class="label">Client cash (SAR)</span><span class="value">{{ d.cashHeld | number: '1.0-0' }}</span></div>
        <div class="tile"><span class="label">AUM (SAR)</span><span class="value">{{ d.assetsUnderManagement | number: '1.0-0' }}</span></div>
      </div>

      <div class="card">
        <div class="card-head"><h2>Recent fund orders</h2><a routerLink="/orders">All orders</a></div>
        <table>
          <tbody>
            @for (o of d.recentOrders; track o.id) {
              <tr><td>{{ o.orderNumber }}</td><td>{{ o.customerName }}</td><td><oms-badge [value]="o.side" /></td><td>{{ o.fundCode }}</td>
                <td class="num">{{ o.amount | number: '1.2-2' }}</td><td><oms-badge [value]="o.status" /></td><td class="small muted">{{ o.createdAt | date: 'short' }}</td></tr>
            } @empty { <tr><td class="muted">No orders yet.</td></tr> }
          </tbody>
        </table>
      </div>

      <div class="card">
        <div class="card-head"><h2>Recent batch jobs</h2><a routerLink="/jobs">All runs</a></div>
        <table>
          <tbody>
            @for (j of d.recentJobs; track j.jobName + j.id) {
              <tr><td>{{ j.jobName }}</td><td><oms-badge [value]="j.status" /></td><td class="small">{{ j.message }}</td><td class="small muted">{{ j.startedAt | date: 'short' }}</td></tr>
            } @empty { <tr><td class="muted">No job runs yet.</td></tr> }
          </tbody>
        </table>
      </div>
    }
  `,
  styles: `a.tile { color: inherit; text-decoration: none; } a.tile:hover { border-color: var(--primary); }`,
})
export class DashboardPage {
  private readonly api = inject(ApiService);
  protected readonly d = signal<BackOfficeDashboard | null>(null);
  protected readonly error = signal('');

  constructor() { this.load(); }

  load() {
    this.api.dashboard().subscribe({ next: (d) => this.d.set(d), error: (e) => this.error.set(errorMessage(e)) });
  }
}
