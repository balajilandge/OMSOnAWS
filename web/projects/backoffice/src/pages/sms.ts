import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { ApiService, Badge, SmsLogEntry, errorMessage } from '@oms/shared';

/** SMS sent by the Notifications service for this tenant (numbers and OTP codes masked). */
@Component({
  selector: 'app-sms',
  imports: [Badge, DatePipe],
  template: `
    <div class="page-head"><h1>SMS log</h1><button class="btn" (click)="load()">Refresh</button></div>
    <div class="alert info">
      Sign-in codes and order confirmations go out through the SMS gateway. The gateway is currently <strong>simulated</strong>:
      messages are recorded here, not sent. In this test environment the code of simulated sign-in messages is shown so testers can sign in.
    </div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>Time</th><th>Purpose</th><th>To</th><th>Message</th><th>Status</th><th>Reference</th></tr></thead>
        <tbody>
          @for (m of messages(); track m.id) {
            <tr><td class="small">{{ m.createdAt | date: 'medium' }}</td><td>{{ m.purpose }}</td><td>{{ m.to }}</td>
              <td class="small">{{ m.body }}@if (m.testCode) { <div class="muted">test code: <strong>{{ m.testCode }}</strong></div> }
                @if (m.error) { <div class="small" style="color:#991b1b">{{ m.error }}</div> }</td>
              <td><oms-badge [value]="m.status" /><div class="small muted">{{ m.gateway }}</div></td><td class="small">{{ m.reference }}</td></tr>
          } @empty { <tr><td colspan="6" class="muted">No SMS yet.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class SmsPage {
  private readonly api = inject(ApiService);
  protected readonly messages = signal<SmsLogEntry[]>([]);
  protected readonly error = signal('');

  constructor() { this.load(); }

  load() {
    this.api.smsLog().subscribe({ next: (m) => this.messages.set(m), error: (e) => this.error.set(errorMessage(e)) });
  }
}
