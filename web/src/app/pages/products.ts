import { Observable } from 'rxjs';
import { CurrencyPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService, errorMessage } from '../core/api.service';
import { Product } from '../core/models';

@Component({
  selector: 'app-products',
  imports: [CurrencyPipe, FormsModule, ReactiveFormsModule],
  template: `
    <div class="page-head">
      <h1>Products</h1>
      <button class="btn primary" (click)="startCreate()">+ New product</button>
    </div>

    <form class="filters" (ngSubmit)="load()">
      <input name="search" placeholder="Search name or SKU" [(ngModel)]="search" />
      <button class="btn" type="submit">Search</button>
    </form>

    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (editingId() !== undefined) {
      <form class="card grid-2" [formGroup]="form" (ngSubmit)="save()">
        <h2 class="span-2">{{ editingId() === null ? 'New product' : 'Edit product' }}</h2>
        <label>SKU <input formControlName="sku" /></label>
        <label>Name <input formControlName="name" /></label>
        <label class="span-2">Description <input formControlName="description" /></label>
        <label>Price <input type="number" step="0.01" min="0" formControlName="price" /></label>
        <label>Stock quantity <input type="number" min="0" formControlName="stockQuantity" /></label>
        <label class="check"><input type="checkbox" formControlName="isActive" /> Active</label>
        <div class="actions span-2">
          <button type="button" class="btn" (click)="editingId.set(undefined)">Cancel</button>
          <button type="submit" class="btn primary" [disabled]="form.invalid">Save</button>
        </div>
      </form>
    }

    <div class="card">
      <table>
        <thead><tr><th>SKU</th><th>Name</th><th class="num">Price</th><th class="num">Stock</th><th>Status</th><th></th></tr></thead>
        <tbody>
          @for (p of products(); track p.id) {
            <tr [class.inactive]="!p.isActive">
              <td>{{ p.sku }}</td>
              <td>{{ p.name }}<div class="muted small">{{ p.description }}</div></td>
              <td class="num">{{ p.price | currency }}</td>
              <td class="num" [class.low]="p.stockQuantity < 10">{{ p.stockQuantity }}</td>
              <td>{{ p.isActive ? 'Active' : 'Inactive' }}</td>
              <td class="row-actions">
                <button class="btn link" (click)="startEdit(p)">Edit</button>
                <button class="btn link danger" (click)="remove(p)">Delete</button>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="6" class="muted">No products.</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class Products {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  protected readonly products = signal<Product[]>([]);
  protected readonly error = signal('');
  /** undefined = form hidden, null = creating, number = editing that id */
  protected readonly editingId = signal<number | null | undefined>(undefined);
  protected search = '';

  protected readonly form = this.fb.nonNullable.group({
    sku: ['', [Validators.required, Validators.maxLength(50)]],
    name: ['', [Validators.required, Validators.maxLength(200)]],
    description: [''],
    price: [0, [Validators.required, Validators.min(0)]],
    stockQuantity: [0, [Validators.required, Validators.min(0)]],
    isActive: [true],
  });

  constructor() { this.load(); }

  load() {
    this.api.products(this.search).subscribe({ next: (p) => this.products.set(p), error: (e) => this.error.set(errorMessage(e)) });
  }

  startCreate() { this.form.reset(); this.editingId.set(null); }

  startEdit(p: Product) {
    this.form.reset({ ...p, description: p.description ?? '' });
    this.editingId.set(p.id);
  }

  save() {
    const id = this.editingId();
    const body = this.form.getRawValue();
    const req: Observable<unknown> = id == null ? this.api.createProduct(body) : this.api.updateProduct(id, body);
    this.error.set('');
    req.subscribe({ next: () => { this.editingId.set(undefined); this.load(); }, error: (e) => this.error.set(errorMessage(e)) });
  }

  remove(p: Product) {
    if (!confirm(`Delete product ${p.sku}?`)) return;
    this.error.set('');
    this.api.deleteProduct(p.id).subscribe({ next: () => this.load(), error: (e) => this.error.set(errorMessage(e)) });
  }
}
