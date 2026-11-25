import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService, Badge, MyCash, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-cash',
  imports: [Badge, DatePipe, DecimalPipe, ReactiveFormsModule],
  template: `
    <div class="page-head"><h1>Cash</h1><button class="btn" (click)="load()">Refresh</button></div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    @if (message()) { <div class="alert success">{{ message() }}</div> }

    @if (cash(); as c) {
      <div class="tiles">
        <div class="tile"><span class="label">Account</span><span class="value small">{{ c.account.accountNumber }}</span><span class="muted small">{{ c.account.currency }}</span></div>
        <div class="tile"><span class="label">Balance</span><span class="value">{{ c.account.balance | number: '1.2-2' }}</span></div>
        <div class="tile"><span class="label">Reserved</span><span class="value">{{ c.account.reserved | number: '1.2-2' }}</span><span class="muted small">pending orders and withdrawals</span></div>
        <div class="tile"><span class="label">Available</span><span class="value">{{ c.account.available | number: '1.2-2' }}</span></div>
      </div>

      <div class="grid-2">
        <form class="card stack" [formGroup]="depositForm" (ngSubmit)="deposit()">
          <h2>Add cash</h2>
          <p class="muted small">Transfer to your ANB virtual account, then tell us the transfer reference. The ANB deposit job credits it.
            (Test tip: a reference starting with REJECT simulates an unmatched transfer.)</p>
          <label>Amount <input type="number" formControlName="amount" min="1" step="0.01" /></label>
          <label>ANB transfer reference <input formControlName="bankReference" /></label>
          <button class="btn primary" type="submit" [disabled]="depositForm.invalid">Notify deposit</button>
        </form>
        <form class="card stack" [formGroup]="withdrawForm" (ngSubmit)="withdraw()">
          <h2>Withdraw</h2>
          <p class="muted small">The amount is reserved now and paid by the ANB withdrawals job.</p>
          <label>Amount <input type="number" formControlName="amount" min="1" step="0.01" /></label>
          <label>Your IBAN <input formControlName="iban" placeholder="SA0380000000608010167519" /></label>
          <button class="btn primary" type="submit" [disabled]="withdrawForm.invalid">Request withdrawal</button>
        </form>
      </div>

      <div class="card">
        <h2>Requests</h2>
        <table>
          <thead><tr><th>#</th><th>Type</th><th class="num">Amount</th><th>Status</th><th>Reference</th><th>Notes</th><th>Requested</th></tr></thead>
          <tbody>
            @for (r of c.requests; track r.id) {
              <tr><td>{{ r.id }}</td><td><oms-badge [value]="r.type" /></td><td class="num">{{ r.amount | number: '1.2-2' }}</td>
                <td><oms-badge [value]="r.status" /></td><td class="small">{{ r.bankReference ?? r.iban }}</td><td class="small muted">{{ r.notes }}</td>
                <td class="small">{{ r.createdAt | date: 'short' }}</td></tr>
            } @empty { <tr><td colspan="7" class="muted">No requests yet.</td></tr> }
          </tbody>
        </table>
      </div>

      <div class="card">
        <h2>Transactions</h2>
        <table>
          <thead><tr><th>Date</th><th>Type</th><th>Reference</th><th class="num">Amount</th><th class="num">Balance</th></tr></thead>
          <tbody>
            @for (t of c.transactions; track t.id) {
              <tr><td class="small">{{ t.createdAt | date: 'short' }}</td><td><oms-badge [value]="t.type" /></td><td>{{ t.reference }}</td>
                <td class="num" [class.pos]="t.amount > 0" [class.neg]="t.amount < 0">{{ t.amount | number: '1.2-2' }}</td>
                <td class="num">{{ t.balanceAfter | number: '1.2-2' }}</td></tr>
            } @empty { <tr><td colspan="5" class="muted">No transactions yet.</td></tr> }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class CashPage {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  protected readonly cash = signal<MyCash | null>(null);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly depositForm = this.fb.nonNullable.group({
    amount: [10000, [Validators.required, Validators.min(1)]],
    bankReference: ['', Validators.required],
  });
  protected readonly withdrawForm = this.fb.nonNullable.group({
    amount: [1000, [Validators.required, Validators.min(1)]],
    iban: ['', [Validators.required, Validators.pattern(/^[A-Z]{2}[0-9A-Z]{13,32}$/)]],
  });

  constructor() { this.load(); }

  load() {
    this.api.myCash().subscribe({ next: (c) => this.cash.set(c), error: (e) => this.error.set(errorMessage(e)) });
  }

  deposit() {
    const v = this.depositForm.getRawValue();
    this.run(this.api.deposit(v.amount, v.bankReference), 'Deposit notified. It is credited when the ANB deposit job next runs.');
    this.depositForm.controls.bankReference.reset();
  }

  withdraw() {
    const v = this.withdrawForm.getRawValue();
    this.run(this.api.withdraw(v.amount, v.iban.replace(/\s/g, '').toUpperCase()), 'Withdrawal requested. It is paid when the ANB withdrawals job next runs.');
  }

  private run(req: ReturnType<ApiService['deposit']>, ok: string) {
    this.error.set('');
    this.message.set('');
    req.subscribe({ next: () => { this.message.set(ok); this.load(); }, error: (e) => this.error.set(errorMessage(e)) });
  }
}
