import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, Badge, CustomerSummary, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-customers',
  imports: [Badge, DatePipe, DecimalPipe, FormsModule],
  template: `
    <h1>Customers</h1>
    <form class="filters" (ngSubmit)="load()">
      <input name="search" placeholder="Search name or email" [(ngModel)]="search" />
      <button class="btn" type="submit">Search</button>
    </form>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>Customer</th><th>Name</th><th>Email</th><th>KYC</th><th>Cash account</th><th class="num">Balance</th><th class="num">Available</th><th>Registered</th></tr></thead>
        <tbody>
          @for (c of customers(); track c.id) {
            <tr><td>{{ c.customerNumber }}</td><td>{{ c.fullName }}</td><td>{{ c.email }}</td><td><oms-badge [value]="c.kycStatus" /></td>
              <td>{{ c.accountNumber ?? '—' }}</td><td class="num">{{ c.cashBalance | number: '1.2-2' }}</td>
              <td class="num">{{ c.cashAvailable | number: '1.2-2' }}</td><td class="small">{{ c.createdAt | date: 'mediumDate' }}</td></tr>
          } @empty { <tr><td colspan="8" class="muted">No customers.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class CustomersPage {
  private readonly api = inject(ApiService);
  protected readonly customers = signal<CustomerSummary[]>([]);
  protected readonly error = signal('');
  protected search = '';

  constructor() { this.load(); }

  load() {
    this.api.customers(this.search).subscribe({ next: (c) => this.customers.set(c), error: (e) => this.error.set(errorMessage(e)) });
  }
}
