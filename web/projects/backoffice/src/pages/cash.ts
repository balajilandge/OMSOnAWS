import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, Badge, CashRequest, CashRequestStatus, CashRequestType, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-cash',
  imports: [Badge, DatePipe, DecimalPipe, FormsModule],
  template: `
    <h1>Cash requests</h1>
    <div class="filters">
      <select [(ngModel)]="type" (ngModelChange)="load()" style="max-width:180px">
        <option value="">All types</option><option value="Deposit">Deposits</option><option value="Withdrawal">Withdrawals</option>
      </select>
      <select [(ngModel)]="status" (ngModelChange)="load()" style="max-width:180px">
        <option value="">All statuses</option><option value="Pending">Pending</option><option value="Completed">Completed</option><option value="Rejected">Rejected</option>
      </select>
      <button class="btn" (click)="load()">Refresh</button>
    </div>
    <p class="muted small">Deposits are confirmed by the ANB cash deposit job; withdrawals are paid by the ANB withdrawals job.</p>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>#</th><th>Account</th><th>Customer</th><th>Type</th><th class="num">Amount</th><th>Status</th><th>Bank ref / IBAN</th><th>Notes</th><th>Requested</th><th>Processed</th></tr></thead>
        <tbody>
          @for (r of requests(); track r.id) {
            <tr><td>{{ r.id }}</td><td>{{ r.accountNumber }}</td><td>{{ r.customerName }}</td><td><oms-badge [value]="r.type" /></td>
              <td class="num">{{ r.amount | number: '1.2-2' }}</td><td><oms-badge [value]="r.status" /></td>
              <td class="small">{{ r.bankReference }}@if (r.iban) {<br />{{ r.iban }}}</td><td class="small muted">{{ r.notes }}</td>
              <td class="small">{{ r.createdAt | date: 'short' }}</td><td class="small">{{ r.processedAt | date: 'short' }}</td></tr>
          } @empty { <tr><td colspan="10" class="muted">No requests.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class CashPage {
  private readonly api = inject(ApiService);
  protected readonly requests = signal<CashRequest[]>([]);
  protected readonly error = signal('');
  protected type: CashRequestType | '' = '';
  protected status: CashRequestStatus | '' = '';

  constructor() { this.load(); }

  load() {
    this.api.cashRequests({ type: this.type, status: this.status }).subscribe({
      next: (r) => this.requests.set(r), error: (e) => this.error.set(errorMessage(e)),
    });
  }
}
