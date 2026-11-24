import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { APP_CONFIG } from './app-config';
import {
  CreateOrder, Customer, CustomerUpsert, Dashboard, OrderDetail, OrderStatus, OrderSummary, Product, ProductUpsert,
} from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = inject(APP_CONFIG).apiBaseUrl.replace(/\/$/, '');

  private params(obj: Record<string, string | number | boolean | null | undefined>): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(obj)) if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
    return p;
  }

  dashboard() { return this.http.get<Dashboard>(`${this.base}/dashboard`); }

  customers(search?: string) { return this.http.get<Customer[]>(`${this.base}/customers`, { params: this.params({ search }) }); }
  createCustomer(c: CustomerUpsert) { return this.http.post<Customer>(`${this.base}/customers`, c); }
  updateCustomer(id: number, c: CustomerUpsert) { return this.http.put<void>(`${this.base}/customers/${id}`, c); }
  deleteCustomer(id: number) { return this.http.delete<void>(`${this.base}/customers/${id}`); }

  products(search?: string, activeOnly = false) {
    return this.http.get<Product[]>(`${this.base}/products`, { params: this.params({ search, activeOnly }) });
  }
  createProduct(p: ProductUpsert) { return this.http.post<Product>(`${this.base}/products`, p); }
  updateProduct(id: number, p: ProductUpsert) { return this.http.put<void>(`${this.base}/products/${id}`, p); }
  deleteProduct(id: number) { return this.http.delete<void>(`${this.base}/products/${id}`); }

  orders(filter: { status?: OrderStatus | ''; customerId?: number | null; search?: string } = {}) {
    return this.http.get<OrderSummary[]>(`${this.base}/orders`, { params: this.params(filter) });
  }
  order(id: number) { return this.http.get<OrderDetail>(`${this.base}/orders/${id}`); }
  nextStatuses(id: number) { return this.http.get<OrderStatus[]>(`${this.base}/orders/${id}/next-statuses`); }
  createOrder(o: CreateOrder) { return this.http.post<OrderDetail>(`${this.base}/orders`, o); }
  updateOrderStatus(id: number, status: OrderStatus) {
    return this.http.put<OrderDetail>(`${this.base}/orders/${id}/status`, { status });
  }
}

/** Turns an API error (ProblemDetails / validation errors) into a readable message. */
export function errorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'Cannot reach the API. Is it running?';
    const body = err.error;
    if (body?.errors) return Object.values(body.errors as Record<string, string[]>).flat().join(' ');
    if (body?.title) return body.title;
    return `${err.status} ${err.statusText}`;
  }
  return String(err);
}
