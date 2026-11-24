import { Observable } from 'rxjs';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../core/api.service';
import { Customer } from '../core/models';

@Component({
  selector: 'app-customers',
  imports: [FormsModule, ReactiveFormsModule, RouterLink],
  template: `
    <div class="page-head">
      <h1>Customers</h1>
      <button class="btn primary" (click)="startCreate()">+ New customer</button>
    </div>

    <form class="filters" (ngSubmit)="load()">
      <input name="search" placeholder="Search name or email" [(ngModel)]="search" />
      <button class="btn" type="submit">Search</button>
    </form>

    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (editingId() !== undefined) {
      <form class="card grid-2" [formGroup]="form" (ngSubmit)="save()">
        <h2 class="span-2">{{ editingId() === null ? 'New customer' : 'Edit customer' }}</h2>
        <label>Name <input formControlName="name" /></label>
        <label>Email <input type="email" formControlName="email" /></label>
        <label>Phone <input formControlName="phone" /></label>
        <label>Address <input formControlName="address" /></label>
        <div class="actions span-2">
          <button type="button" class="btn" (click)="editingId.set(undefined)">Cancel</button>
          <button type="submit" class="btn primary" [disabled]="form.invalid">Save</button>
        </div>
      </form>
    }

    <div class="card">
      <table>
        <thead><tr><th>Name</th><th>Email</th><th>Phone</th><th>Address</th><th class="num">Orders</th><th></th></tr></thead>
        <tbody>
          @for (c of customers(); track c.id) {
            <tr>
              <td>{{ c.name }}</td>
              <td>{{ c.email }}</td>
              <td>{{ c.phone }}</td>
              <td>{{ c.address }}</td>
              <td class="num"><a routerLink="/orders" [queryParams]="{ search: c.name }">{{ c.orderCount }}</a></td>
              <td class="row-actions">
                <button class="btn link" (click)="startEdit(c)">Edit</button>
                <button class="btn link danger" (click)="remove(c)">Delete</button>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="6" class="muted">No customers.</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class Customers {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  protected readonly customers = signal<Customer[]>([]);
  protected readonly error = signal('');
  protected readonly editingId = signal<number | null | undefined>(undefined);
  protected search = '';

  protected readonly form = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    email: ['', [Validators.required, Validators.email]],
    phone: [''],
    address: [''],
  });

  constructor() { this.load(); }

  load() {
    this.api.customers(this.search).subscribe({ next: (c) => this.customers.set(c), error: (e) => this.error.set(errorMessage(e)) });
  }

  startCreate() { this.form.reset(); this.editingId.set(null); }

  startEdit(c: Customer) {
    this.form.reset({ name: c.name, email: c.email, phone: c.phone ?? '', address: c.address ?? '' });
    this.editingId.set(c.id);
  }

  save() {
    const id = this.editingId();
    const v = this.form.getRawValue();
    const body = { ...v, phone: v.phone || null, address: v.address || null };
    const req: Observable<unknown> = id == null ? this.api.createCustomer(body) : this.api.updateCustomer(id, body);
    this.error.set('');
    req.subscribe({ next: () => { this.editingId.set(undefined); this.load(); }, error: (e) => this.error.set(errorMessage(e)) });
  }

  remove(c: Customer) {
    if (!confirm(`Delete customer ${c.name}?`)) return;
    this.error.set('');
    this.api.deleteCustomer(c.id).subscribe({ next: () => this.load(), error: (e) => this.error.set(errorMessage(e)) });
  }
}
