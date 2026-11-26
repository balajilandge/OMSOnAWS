import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { ApiService, Badge, ChatTicket, errorMessage } from '@oms/shared';

/** Customers who asked the chat assistant for a person (handoff). Each request carries the recent conversation. */
@Component({
  selector: 'app-chat-tickets',
  imports: [Badge, DatePipe],
  template: `
    <div class="page-head"><h1>Chat requests</h1><button class="btn" (click)="load()">Refresh</button></div>
    <div class="alert info">
      Requests raised from the customer chat assistant with "Talk to a person". The assistant never gives investment advice, so
      recommendation questions end up here. Contact the customer and use the conversation for context.
    </div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>Reference</th><th>Customer</th><th>Note</th><th>Raised</th><th>Status</th><th></th></tr></thead>
        <tbody>
          @for (t of tickets(); track t.id) {
            <tr>
              <td><strong>{{ t.reference }}</strong></td><td>{{ t.customerName }} <span class="muted small">C{{ t.customerId }}</span></td>
              <td class="small">{{ t.note }}</td><td class="small">{{ t.createdAt | date: 'medium' }}</td>
              <td><oms-badge [value]="t.status" /></td>
              <td class="row-actions"><button class="btn link" (click)="toggle(t.id)">{{ open() === t.id ? 'Hide' : 'Conversation' }}</button></td>
            </tr>
            @if (open() === t.id) {
              <tr><td colspan="6">
                @for (m of t.transcript; track $index) {
                  <div class="small"><strong>{{ m.role === 'user' ? 'Customer' : 'Assistant' }}</strong> · {{ m.at | date: 'shortTime' }}: {{ m.text }}</div>
                } @empty { <span class="muted small">No conversation attached.</span> }
              </td></tr>
            }
          } @empty { <tr><td colspan="6" class="muted">No requests yet.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class ChatTicketsPage {
  private readonly api = inject(ApiService);
  protected readonly tickets = signal<ChatTicket[]>([]);
  protected readonly open = signal('');
  protected readonly error = signal('');

  constructor() { this.load(); }

  load() {
    this.api.chatTickets().subscribe({ next: (t) => this.tickets.set(t), error: (e) => this.error.set(errorMessage(e)) });
  }

  toggle(id: string) { this.open.update((o) => (o === id ? '' : id)); }
}
