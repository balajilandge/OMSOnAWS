import { DecimalPipe, LowerCasePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService, Fund, OrderSide, Portfolio, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-funds',
  imports: [DecimalPipe, FormsModule, LowerCasePipe],
  template: `
    <h1>Funds</h1>
    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (selected(); as f) {
      <form class="card" (ngSubmit)="place()">
        <div class="card-head">
          <h2>{{ f.name }} <span class="muted">({{ f.code }})</span></h2>
          <div class="segmented">
            <button type="button" [class.on]="side() === 'Buy'" (click)="side.set('Buy')">Buy</button>
            <button type="button" [class.on]="side() === 'Sell'" (click)="side.set('Sell')">Sell</button>
          </div>
        </div>
        <div class="grid-2">
          @if (side() === 'Buy') {
            <label>Amount to invest ({{ f.currency }}) <input type="number" name="amount" [(ngModel)]="amount" [min]="f.minInvestment" step="0.01" required /></label>
            <p class="muted small">Minimum {{ f.minInvestment | number: '1.2-2' }}. Available cash: {{ portfolio()?.cashAvailable ?? 0 | number: '1.2-2' }}.
              Indicative units at today's NAV: {{ (amount || 0) / f.nav | number: '1.4-4' }}.</p>
          } @else {
            <label>Units to sell <input type="number" name="units" [(ngModel)]="units" min="0.0001" step="0.0001" required /></label>
            <p class="muted small">You hold {{ heldUnits() | number: '1.4-4' }} units. Indicative proceeds: {{ (units || 0) * f.nav | number: '1.2-2' }} {{ f.currency }}.</p>
          }
        </div>
        <p class="muted small">Buy orders reserve the amount from your available cash, then execute at the next NAV (APX sync).</p>
        <div class="actions">
          <button type="button" class="btn" (click)="selected.set(null)">Cancel</button>
          <button type="submit" class="btn primary" [disabled]="busy()">Place {{ side() | lowercase }} order</button>
        </div>
      </form>
    }

    <div class="card">
      <table>
        <thead><tr><th>Fund</th><th>Category</th><th class="num">NAV</th><th>NAV date</th><th class="num">Min. investment</th><th></th></tr></thead>
        <tbody>
          @for (f of funds(); track f.id) {
            <tr [class.selected]="selected()?.id === f.id">
              <td><strong>{{ f.code }}</strong> {{ f.name }}</td><td>{{ f.category }}</td>
              <td class="num">{{ f.nav | number: '1.4-4' }}</td><td>{{ f.navDate }}</td>
              <td class="num">{{ f.minInvestment | number: '1.2-2' }} {{ f.currency }}</td>
              <td class="row-actions"><button class="btn" (click)="open(f)">Trade</button></td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class FundsPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  protected readonly funds = signal<Fund[]>([]);
  protected readonly portfolio = signal<Portfolio | null>(null);
  protected readonly selected = signal<Fund | null>(null);
  protected readonly side = signal<OrderSide>('Buy');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected amount: number | null = null;
  protected units: number | null = null;
  protected readonly heldUnits = computed(() =>
    this.portfolio()?.holdings.find((h) => h.fundId === this.selected()?.id)?.units ?? 0);

  constructor() {
    this.api.funds().subscribe({ next: (f) => this.funds.set(f), error: (e) => this.error.set(errorMessage(e)) });
    this.api.portfolio().subscribe({ next: (p) => this.portfolio.set(p), error: (e) => this.error.set(errorMessage(e)) });
  }

  open(f: Fund) {
    this.selected.set(f);
    this.amount = f.minInvestment;
    this.units = null;
    this.error.set('');
  }

  place() {
    const f = this.selected();
    if (!f) return;
    const buy = this.side() === 'Buy';
    this.busy.set(true);
    this.error.set('');
    this.api.placeOrder({ fundId: f.id, side: this.side(), amount: buy ? this.amount : null, units: buy ? null : this.units }).subscribe({
      next: () => void this.router.navigateByUrl('/orders'),
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }
}
