import { CurrencyPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormArray, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../core/api.service';
import { Customer, Product } from '../core/models';

@Component({
  selector: 'app-order-create',
  imports: [CurrencyPipe, ReactiveFormsModule, RouterLink],
  template: `
    <p><a routerLink="/orders">← Back to orders</a></p>
    <h1>New order</h1>
    @if (error()) { <div class="alert error">{{ error() }}</div> }

    <form [formGroup]="form" (ngSubmit)="submit()">
      <section class="card grid-2">
        <label>Customer
          <select formControlName="customerId" (change)="onCustomerChange()">
            <option [ngValue]="null" disabled>Select a customer…</option>
            @for (c of customers(); track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
          </select>
        </label>
        <label>Shipping address
          <input formControlName="shippingAddress" placeholder="Defaults to customer address" />
        </label>
        <label class="span-2">Notes
          <textarea formControlName="notes" rows="2"></textarea>
        </label>
      </section>

      <section class="card">
        <div class="card-head"><h2>Items</h2><button type="button" class="btn" (click)="addItem()">+ Add item</button></div>
        <table formArrayName="items">
          <thead><tr><th>Product</th><th class="num">In stock</th><th class="num">Unit price</th><th class="num">Qty</th><th class="num">Line total</th><th></th></tr></thead>
          <tbody>
            @for (row of items.controls; track row; let i = $index) {
              <tr [formGroupName]="i">
                <td>
                  <select formControlName="productId">
                    <option [ngValue]="null" disabled>Select a product…</option>
                    @for (p of products(); track p.id) {
                      <option [ngValue]="p.id" [disabled]="p.stockQuantity === 0">{{ p.sku }} — {{ p.name }}</option>
                    }
                  </select>
                </td>
                <td class="num">{{ product(row.value.productId)?.stockQuantity ?? '—' }}</td>
                <td class="num">{{ (product(row.value.productId)?.price ?? 0) | currency }}</td>
                <td class="num"><input type="number" min="1" formControlName="quantity" class="qty" /></td>
                <td class="num">{{ lineTotal(i) | currency }}</td>
                <td><button type="button" class="btn link" (click)="removeItem(i)" [disabled]="items.length === 1">Remove</button></td>
              </tr>
            }
          </tbody>
          <tfoot><tr><td colspan="4" class="num"><strong>Total</strong></td><td class="num"><strong>{{ total() | currency }}</strong></td><td></td></tr></tfoot>
        </table>
      </section>

      <div class="actions">
        <a class="btn" routerLink="/orders">Cancel</a>
        <button class="btn primary" type="submit" [disabled]="form.invalid || saving()">{{ saving() ? 'Placing…' : 'Place order' }}</button>
      </div>
    </form>
  `,
})
export class OrderCreate {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);
  private readonly router = inject(Router);

  protected readonly customers = signal<Customer[]>([]);
  protected readonly products = signal<Product[]>([]);
  protected readonly error = signal('');
  protected readonly saving = signal(false);

  protected readonly form = this.fb.group({
    customerId: this.fb.control<number | null>(null, Validators.required),
    shippingAddress: [''],
    notes: [''],
    items: this.fb.array([this.newItem()]),
  });

  private readonly formValue = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });
  protected readonly total = computed(() => {
    this.formValue();
    return this.items.controls.reduce((sum, _, i) => sum + this.lineTotal(i), 0);
  });

  constructor() {
    this.api.customers().subscribe({ next: (c) => this.customers.set(c), error: (e) => this.error.set(errorMessage(e)) });
    this.api.products(undefined, true).subscribe({ next: (p) => this.products.set(p), error: (e) => this.error.set(errorMessage(e)) });
  }

  get items() { return this.form.controls.items as FormArray; }

  private newItem() {
    return this.fb.group({
      productId: this.fb.control<number | null>(null, Validators.required),
      quantity: this.fb.control<number>(1, [Validators.required, Validators.min(1)]),
    });
  }

  addItem() { this.items.push(this.newItem()); }
  removeItem(i: number) { this.items.removeAt(i); }

  product(id: number | null | undefined) { return this.products().find((p) => p.id === id); }

  lineTotal(i: number): number {
    const v = this.items.at(i).value as { productId: number | null; quantity: number };
    return (this.product(v.productId)?.price ?? 0) * (v.quantity || 0);
  }

  onCustomerChange() {
    const c = this.customers().find((x) => x.id === this.form.value.customerId);
    if (c && !this.form.value.shippingAddress) this.form.patchValue({ shippingAddress: c.address ?? '' });
  }

  submit() {
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    this.saving.set(true);
    this.error.set('');
    this.api.createOrder({
      customerId: v.customerId!,
      shippingAddress: v.shippingAddress || null,
      notes: v.notes || null,
      items: (v.items as { productId: number; quantity: number }[]).map((i) => ({ productId: i.productId, quantity: i.quantity })),
    }).subscribe({
      next: (o) => this.router.navigate(['/orders', o.id]),
      error: (e) => { this.error.set(errorMessage(e)); this.saving.set(false); },
    });
  }
}
