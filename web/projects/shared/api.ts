import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { APP_CONFIG } from './config';
import {
  AuthResponse, BackOfficeDashboard, CashRequest, CashRequestStatus, CashRequestType, CustomerSummary, Fund, FundOrder,
  FundOrderStatus, FundUpsert, JobRun, KycApplication, KycApplicationStatus, KycSubmission, MyCash, MyKyc, PlaceOrder,
  Portfolio, Register, User,
} from './models';

/** One client for the four microservices. Each lives under its own /api/{service} prefix. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = inject(APP_CONFIG).apiBaseUrl.replace(/\/$/, '');

  private params(obj: Record<string, string | number | boolean | null | undefined>): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(obj)) if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
    return p;
  }

  // ---- Auth service ----
  register(r: Register) { return this.http.post<AuthResponse>(`${this.base}/auth/register`, r); }
  login(email: string, password: string) { return this.http.post<AuthResponse>(`${this.base}/auth/login`, { email, password }); }
  me() { return this.http.get<User>(`${this.base}/auth/me`); }

  // ---- KYC service ----
  myKyc() { return this.http.get<MyKyc>(`${this.base}/kyc/me`); }
  submitKyc(k: KycSubmission) { return this.http.post<MyKyc>(`${this.base}/kyc/me`, k); }
  kycApplications(status?: KycApplicationStatus | '') {
    return this.http.get<KycApplication[]>(`${this.base}/kyc/applications`, { params: this.params({ status }) });
  }
  approveKyc(id: number, notes: string | null) { return this.http.post<KycApplication>(`${this.base}/kyc/applications/${id}/approve`, { notes }); }
  rejectKyc(id: number, notes: string) { return this.http.post<KycApplication>(`${this.base}/kyc/applications/${id}/reject`, { notes }); }
  customers(search?: string) { return this.http.get<CustomerSummary[]>(`${this.base}/kyc/customers`, { params: this.params({ search }) }); }

  // ---- Cash management service ----
  myCash() { return this.http.get<MyCash>(`${this.base}/cash/me`); }
  deposit(amount: number, bankReference: string) { return this.http.post<CashRequest>(`${this.base}/cash/me/deposits`, { amount, bankReference }); }
  withdraw(amount: number, iban: string) { return this.http.post<CashRequest>(`${this.base}/cash/me/withdrawals`, { amount, iban }); }
  cashRequests(filter: { type?: CashRequestType | ''; status?: CashRequestStatus | '' } = {}) {
    return this.http.get<CashRequest[]>(`${this.base}/cash/requests`, { params: this.params(filter) });
  }

  // ---- Fund order management service ----
  funds(activeOnly = true) { return this.http.get<Fund[]>(`${this.base}/orders/funds`, { params: this.params({ activeOnly }) }); }
  createFund(f: FundUpsert) { return this.http.post<Fund>(`${this.base}/orders/funds`, f); }
  updateFund(id: number, f: FundUpsert) { return this.http.put<Fund>(`${this.base}/orders/funds/${id}`, f); }
  myOrders() { return this.http.get<FundOrder[]>(`${this.base}/orders/me`); }
  portfolio() { return this.http.get<Portfolio>(`${this.base}/orders/me/portfolio`); }
  placeOrder(o: PlaceOrder) { return this.http.post<FundOrder>(`${this.base}/orders/me`, o); }
  cancelOrder(id: number) { return this.http.post<FundOrder>(`${this.base}/orders/me/${id}/cancel`, {}); }
  allOrders(filter: { status?: FundOrderStatus | ''; search?: string } = {}) {
    return this.http.get<FundOrder[]>(`${this.base}/orders/admin/orders`, { params: this.params(filter) });
  }
  dashboard() { return this.http.get<BackOfficeDashboard>(`${this.base}/orders/admin/dashboard`); }
  jobRuns() { return this.http.get<JobRun[]>(`${this.base}/orders/admin/jobs`); }
}

/** Turns an API error (ProblemDetails / validation errors) into a readable message. */
export function errorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'Cannot reach the API. Is it running?';
    const body = err.error;
    if (body?.errors) return Object.values(body.errors as Record<string, string[]>).flat().join(' ');
    if (body?.title) return body.title;
    if (err.status === 502 || err.status === 503 || err.status === 504) return 'The service is starting up. Please retry in a moment.';
    return `${err.status} ${err.statusText}`;
  }
  return String(err);
}
