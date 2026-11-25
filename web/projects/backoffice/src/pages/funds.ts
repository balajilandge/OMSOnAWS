import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService, Fund, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-funds',
  imports: [DecimalPipe, ReactiveFormsModule],
  template: `
    <div class="page-head"><h1>Funds</h1><button class="btn primary" (click)="startCreate()">+ New fund</button></div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (editingId() !== undefined) {
      <form class="card grid-2" [formGroup]="form" (ngSubmit)="save()">
        <h2 class="span-2">{{ editingId() === null ? 'New fund' : 'Edit fund' }}</h2>
        <label>Code <input formControlName="code" /></label>
        <label>Name <input formControlName="name" /></label>
        <label>Category <input formControlName="category" /></label>
        <label>NAV (manual override; APX sync normally sets it) <input type="number" step="0.0001" formControlName="nav" /></label>
        <label>Minimum investment <input type="number" formControlName="minInvestment" /></label>
        <label class="check"><input type="checkbox" formControlName="isActive" /> Open for orders</label>
        <div class="actions span-2">
          <button type="button" class="btn" (click)="editingId.set(undefined)">Cancel</button>
          <button type="submit" class="btn primary" [disabled]="form.invalid">Save</button>
        </div>
      </form>
    }

    <div class="card">
      <table>
        <thead><tr><th>Code</th><th>Name</th><th>Category</th><th class="num">NAV</th><th>NAV date</th><th class="num">Min. investment</th><th>Status</th><th></th></tr></thead>
        <tbody>
          @for (f of funds(); track f.id) {
            <tr [class.inactive]="!f.isActive">
              <td>{{ f.code }}</td><td>{{ f.name }}</td><td>{{ f.category }}</td><td class="num">{{ f.nav | number: '1.4-4' }}</td><td>{{ f.navDate }}</td>
              <td class="num">{{ f.minInvestment | number: '1.2-2' }}</td><td>{{ f.isActive ? 'Open' : 'Closed' }}</td>
              <td class="row-actions"><button class="btn link" (click)="startEdit(f)">Edit</button></td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class FundsPage {
  private readonly api = inject(ApiService);
  protected readonly funds = signal<Fund[]>([]);
  protected readonly error = signal('');
  protected readonly editingId = signal<number | null | undefined>(undefined);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    code: ['', [Validators.required, Validators.maxLength(20)]],
    name: ['', Validators.required],
    category: ['', Validators.required],
    nav: [10, [Validators.required, Validators.min(0.0001)]],
    minInvestment: [1000, [Validators.required, Validators.min(0)]],
    isActive: [true],
  });

  constructor() { this.load(); }

  load() {
    this.api.funds(false).subscribe({ next: (f) => this.funds.set(f), error: (e) => this.error.set(errorMessage(e)) });
  }

  startCreate() {
    this.form.reset();
    this.form.controls.code.enable();
    this.editingId.set(null);
  }

  startEdit(f: Fund) {
    this.form.reset({ code: f.code, name: f.name, category: f.category, nav: f.nav, minInvestment: f.minInvestment, isActive: f.isActive });
    this.form.controls.code.disable();
    this.editingId.set(f.id);
  }

  save() {
    const id = this.editingId();
    const body = this.form.getRawValue();
    const req = id == null ? this.api.createFund(body) : this.api.updateFund(id, body);
    this.error.set('');
    req.subscribe({ next: () => { this.editingId.set(undefined); this.load(); }, error: (e) => this.error.set(errorMessage(e)) });
  }
}
