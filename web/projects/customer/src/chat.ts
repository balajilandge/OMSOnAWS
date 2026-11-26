import { DatePipe } from '@angular/common';
import { Component, ElementRef, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { APP_CONFIG, ApiService, AuthStore, errorMessage } from '@oms/shared';

interface Bubble { role: 'user' | 'assistant'; text: string; at: Date }

const STORAGE_KEY = 'oms.chat';

/**
 * Customer assistant: answers questions about the customer's own balance, orders and portfolio, and explains how the
 * platform works. It never gives investment advice; "Talk to a person" raises a request for an adviser.
 */
@Component({
  selector: 'app-chat',
  imports: [DatePipe, FormsModule],
  template: `
    @if (auth.user()) {
      @if (!open()) {
        <button class="chat-fab" (click)="open.set(true)" aria-label="Open chat assistant">Chat</button>
      } @else {
        <section class="chat-panel" aria-label="Chat assistant">
          <header>
            <strong>{{ tenant }} assistant</strong>
            <button class="btn link" (click)="open.set(false)" aria-label="Close chat">✕</button>
          </header>
          <div class="chat-log" #log>
            @if (!messages().length) {
              <p class="muted small">Hi {{ firstName }}! Ask about your balance, orders or portfolio, or how deposits, withdrawals and orders work.
                I can't give investment advice.</p>
              <div class="chips">
                @for (s of suggestions; track s) { <button class="btn" type="button" (click)="send(s)">{{ s }}</button> }
              </div>
            }
            @for (m of messages(); track $index) {
              <div class="bubble" [class.me]="m.role === 'user'">
                <div class="text">{{ m.text }}</div>
                <div class="when">{{ m.at | date: 'shortTime' }}</div>
              </div>
            }
            @if (busy()) { <div class="bubble"><div class="text muted">Typing…</div></div> }
            @if (error()) { <div class="alert error small">{{ error() }}</div> }
            @if (ticket()) { <div class="alert info small">Request {{ ticket() }} raised. An adviser will contact you.</div> }
          </div>
          <form class="chat-input" (ngSubmit)="send(draft)">
            <input name="draft" [(ngModel)]="draft" placeholder="Type your question" autocomplete="off" maxlength="1000" [disabled]="busy()" />
            <button class="btn primary" type="submit" [disabled]="busy() || !draft.trim()">Send</button>
          </form>
          <footer>
            <button class="btn link small" type="button" (click)="handoff()" [disabled]="!!ticket() || busy()">Talk to a person</button>
            <button class="btn link small" type="button" (click)="reset()">New chat</button>
          </footer>
        </section>
      }
    }
  `,
})
export class ChatWidget {
  protected readonly auth = inject(AuthStore);
  private readonly api = inject(ApiService);
  protected readonly tenant = inject(APP_CONFIG).tenant.name;

  protected readonly open = signal(false);
  protected readonly messages = signal<Bubble[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly ticket = signal('');
  protected draft = '';
  private conversationId: string | null = ChatWidget.load();
  private readonly log = viewChild<ElementRef<HTMLDivElement>>('log');

  protected readonly suggestions = ['What is my balance?', 'Show my orders', 'How do I deposit?', 'What funds do you offer?'];

  constructor() {
    // keep the newest message in view
    effect(() => {
      this.messages(); this.busy();
      setTimeout(() => { const el = this.log()?.nativeElement; if (el) el.scrollTop = el.scrollHeight; });
    });
  }

  protected get firstName() { return this.auth.user()?.fullName.split(' ')[0] ?? ''; }

  send(text: string) {
    text = text.trim();
    if (!text || this.busy()) return;
    this.draft = '';
    this.error.set('');
    this.messages.update((m) => [...m, { role: 'user', text, at: new Date() }]);
    this.busy.set(true);
    this.api.chatSend(text, this.conversationId).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.conversationId = r.conversationId;
        ChatWidget.save(r.conversationId);
        this.messages.update((m) => [...m, { role: 'assistant', text: r.reply, at: new Date() }]);
      },
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  handoff() {
    this.api.chatHandoff(this.conversationId, null).subscribe({
      next: (t) => this.ticket.set(t.reference),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }

  reset() {
    this.messages.set([]);
    this.ticket.set('');
    this.error.set('');
    this.conversationId = null;
    ChatWidget.save(null);
  }

  private static load(): string | null {
    try { return sessionStorage.getItem(STORAGE_KEY); } catch { return null; }
  }

  private static save(id: string | null) {
    try { id ? sessionStorage.setItem(STORAGE_KEY, id) : sessionStorage.removeItem(STORAGE_KEY); } catch { /* storage unavailable */ }
  }
}
