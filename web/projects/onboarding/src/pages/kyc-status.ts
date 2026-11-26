import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { APP_CONFIG, ApiService, Badge, MyKyc, errorMessage } from '@oms/shared';

/** Step 3: review status. Once approved, the customer moves on to the customer portal. */
@Component({
  selector: 'app-kyc-status',
  imports: [Badge, DatePipe, RouterLink],
  template: `
    <div class="steps">
      <span class="step done">1. Create login</span><span class="step done">2. Your details (KYC)</span>
      <span class="step" [class.current]="kyc()?.kycStatus !== 'Approved'" [class.done]="kyc()?.kycStatus === 'Approved'">3. Review</span>
    </div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (kyc(); as k) {
      <div class="card">
        <div class="card-head"><h2>Application status</h2><oms-badge [value]="k.kycStatus" /></div>
        @switch (k.kycStatus) {
          @case ('Pending') {
            <p>Thanks! Our compliance team is reviewing your details. This page updates when you refresh it.</p>
            <button class="btn" (click)="load()">Refresh</button>
          }
          @case ('Approved') {
            <div class="alert success">Your account is open. You can now fund your account and invest.</div>
            @if (customerPortal) { <a class="btn primary" [href]="customerPortal">Go to the investor portal</a> }
          }
          @case ('Rejected') {
            <div class="alert error">{{ k.application?.reviewNotes }}</div>
            <a class="btn primary" routerLink="/kyc">Update and resubmit</a>
          }
          @default { <a class="btn primary" routerLink="/kyc">Complete your details</a> }
        }
        @if (k.application; as a) {
          <dl class="kv" style="margin-top:1rem">
            <dt>Reference</dt><dd>KYC-{{ a.id }}</dd>
            <dt>Submitted</dt><dd>{{ a.submittedAt | date: 'medium' }}</dd>
            @if (a.reviewedAt) { <dt>Reviewed</dt><dd>{{ a.reviewedAt | date: 'medium' }}</dd> }
          </dl>
        }
      </div>
    }
  `,
})
export class KycStatusPage {
  private readonly api = inject(ApiService);
  protected readonly customerPortal = inject(APP_CONFIG).apps?.customer;
  protected readonly kyc = signal<MyKyc | null>(null);
  protected readonly error = signal('');

  constructor() { this.load(); }

  load() {
    this.api.myKyc().subscribe({ next: (k) => this.kyc.set(k), error: (e) => this.error.set(errorMessage(e)) });
  }
}
