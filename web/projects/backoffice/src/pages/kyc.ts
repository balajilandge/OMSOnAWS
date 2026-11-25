import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, Badge, KycApplication, KycApplicationStatus, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-kyc',
  imports: [Badge, DatePipe, DecimalPipe, FormsModule],
  template: `
    <div class="page-head">
      <h1>KYC review</h1>
      <select [(ngModel)]="status" (ngModelChange)="load()" style="width:auto">
        <option value="Pending">Pending</option><option value="Approved">Approved</option><option value="Rejected">Rejected</option><option value="">All</option>
      </select>
    </div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (selected(); as a) {
      <div class="card">
        <div class="card-head"><h2>KYC-{{ a.id }} · {{ a.customerName }}</h2><oms-badge [value]="a.status" /></div>
        <dl class="kv">
          <dt>Customer</dt><dd>{{ a.customerNumber }} · {{ a.customerEmail }}</dd>
          <dt>National ID</dt><dd>{{ a.nationalId }}</dd>
          <dt>Date of birth</dt><dd>{{ a.dateOfBirth }}</dd>
          <dt>Nationality</dt><dd>{{ a.nationality }}</dd>
          <dt>Address</dt><dd>{{ a.address }}</dd>
          <dt>Occupation</dt><dd>{{ a.occupation }}</dd>
          <dt>Source of funds</dt><dd>{{ a.sourceOfFunds }}</dd>
          <dt>Annual income</dt><dd>{{ a.annualIncome | number: '1.0-0' }} SAR</dd>
          <dt>Submitted</dt><dd>{{ a.submittedAt | date: 'medium' }}</dd>
          @if (a.reviewedAt) { <dt>Reviewed</dt><dd>{{ a.reviewedAt | date: 'medium' }} by {{ a.reviewedBy }} — {{ a.reviewNotes }}</dd> }
        </dl>
        @if (a.status === 'Pending') {
          <label style="margin-top:1rem">Review notes (required to reject) <input [(ngModel)]="notes" /></label>
          <div class="actions" style="margin-top:.75rem">
            <button class="btn" (click)="selected.set(null)">Close</button>
            <button class="btn danger" (click)="reject(a)" [disabled]="busy()">Reject</button>
            <button class="btn primary" (click)="approve(a)" [disabled]="busy()">Approve and open account</button>
          </div>
        }
      </div>
    }

    <div class="card">
      <table>
        <thead><tr><th>Ref</th><th>Customer</th><th>National ID</th><th>Source of funds</th><th>Status</th><th>Submitted</th><th></th></tr></thead>
        <tbody>
          @for (a of apps(); track a.id) {
            <tr [class.selected]="selected()?.id === a.id">
              <td>KYC-{{ a.id }}</td><td>{{ a.customerName }}<br /><span class="muted small">{{ a.customerEmail }}</span></td>
              <td>{{ a.nationalId }}</td><td>{{ a.sourceOfFunds }}</td><td><oms-badge [value]="a.status" /></td>
              <td class="small">{{ a.submittedAt | date: 'short' }}</td>
              <td class="row-actions"><button class="btn" (click)="open(a)">{{ a.status === 'Pending' ? 'Review' : 'View' }}</button></td>
            </tr>
          } @empty { <tr><td colspan="7" class="muted">Nothing here.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class KycPage {
  private readonly api = inject(ApiService);
  protected readonly apps = signal<KycApplication[]>([]);
  protected readonly selected = signal<KycApplication | null>(null);
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected status: KycApplicationStatus | '' = 'Pending';
  protected notes = '';

  constructor() { this.load(); }

  load() {
    this.api.kycApplications(this.status).subscribe({ next: (a) => this.apps.set(a), error: (e) => this.error.set(errorMessage(e)) });
  }

  open(a: KycApplication) {
    this.selected.set(a);
    this.notes = '';
    this.error.set('');
  }

  approve(a: KycApplication) { this.review(this.api.approveKyc(a.id, this.notes || null)); }

  reject(a: KycApplication) {
    if (!this.notes.trim()) { this.error.set('Enter review notes explaining the rejection.'); return; }
    this.review(this.api.rejectKyc(a.id, this.notes));
  }

  private review(req: ReturnType<ApiService['approveKyc']>) {
    this.busy.set(true);
    this.error.set('');
    req.subscribe({
      next: (a) => { this.busy.set(false); this.selected.set(a); this.load(); },
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }
}
