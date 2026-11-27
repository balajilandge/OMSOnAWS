import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { forkJoin, map } from 'rxjs';
import { APP_CONFIG } from './config';
import {
  AuthResponse, BackOfficeDashboard, CashAccount, CashRequest, CashRequestStatus, CashRequestType, CustomerSummary, Fund,
  FundOrder, FundOrderStatus, FundUpsert, JobRun, KycApplication, KycApplicationStatus, KycSubmission, MyCash, MyKyc,
  ChatReply, ChatTicket, LoginResult, MfaChallenge, OrderSaga, PlaceOrder, Portfolio, Register, SmsLogEntry, User,
} from './models';

type KycCustomer = Omit<CustomerSummary, 'accountNumber' | 'cashBalance' | 'cashAvailable'>;
interface OrdersPortfolio { currency: string; holdingsValue: number; holdings: Portfolio['holdings']; recentOrders: FundOrder[] }
interface KycStats { customers: number; kycPending: number }
interface CashStats { depositsPending: number; withdrawalsPending: number; cashHeld: number; recentJobs: JobRun[] }
interface OrdersDashboard { ordersPending: number; sagasNeedingAttention: number; assetsUnderManagement: number; recentOrders: FundOrder[]; recentJobs: JobRun[] }

const newestFirst = (a: JobRun, b: JobRun) => b.startedAt.localeCompare(a.startedAt);

/**
 * One client for the four microservices. Each lives under its own /api/{service} prefix and owns its own database,
 * so screens that show data from several services (portfolio, dashboard, customers, jobs) combine their calls here.
 */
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
  /** Registration returns a mobile-verification code challenge; verifyOtp completes it with a session. */
  register(r: Register) { return this.http.post<LoginResult>(`${this.base}/auth/register`, r); }
  /** With sign-in MFA the result is a code challenge (sent by SMS), not a session. */
  login(email: string, password: string) { return this.http.post<LoginResult>(`${this.base}/auth/login`, { email, password }); }
  verifyOtp(challengeId: string, code: string) { return this.http.post<LoginResult>(`${this.base}/auth/login/verify`, { challengeId, code }); }
  resendOtp(challengeId: string) { return this.http.post<MfaChallenge>(`${this.base}/auth/login/resend`, { challengeId }); }

  // ---- Chat service (customer assistant) ----
  chatSend(message: string, conversationId: string | null) {
    return this.http.post<ChatReply>(`${this.base}/chat/messages`, { conversationId, message });
  }
  /** "Talk to a person": raises a request for an adviser with the conversation attached. */
  chatHandoff(conversationId: string | null, note: string | null) {
    return this.http.post<{ reference: string; createdAt: string }>(`${this.base}/chat/handoff`, { conversationId, note });
  }
  chatTickets() { return this.http.get<ChatTicket[]>(`${this.base}/chat/admin/tickets`); }

  // ---- Notifications service ----
  smsLog(take = 100) { return this.http.get<SmsLogEntry[]>(`${this.base}/notify/messages`, { params: this.params({ take }) }); }
  me() { return this.http.get<User>(`${this.base}/auth/me`); }

  // ---- KYC service ----
  myKyc() { return this.http.get<MyKyc>(`${this.base}/kyc/me`); }
  submitKyc(k: KycSubmission) { return this.http.post<MyKyc>(`${this.base}/kyc/me`, k); }
  kycApplications(status?: KycApplicationStatus | '') {
    return this.http.get<KycApplication[]>(`${this.base}/kyc/applications`, { params: this.params({ status }) });
  }
  approveKyc(id: number, notes: string | null) { return this.http.post<KycApplication>(`${this.base}/kyc/applications/${id}/approve`, { notes }); }
  rejectKyc(id: number, notes: string) { return this.http.post<KycApplication>(`${this.base}/kyc/applications/${id}/reject`, { notes }); }
  /** KYC customers joined with their cash accounts (Cash service). */
  customers(search?: string) {
    return forkJoin([
      this.http.get<KycCustomer[]>(`${this.base}/kyc/customers`, { params: this.params({ search }) }),
      this.http.get<(CashAccount & { customerId: number })[]>(`${this.base}/cash/admin/accounts`),
    ]).pipe(map(([customers, accounts]) => customers.map((c): CustomerSummary => {
      const a = accounts.find((x) => x.customerId === c.id);
      return { ...c, accountNumber: a?.accountNumber ?? null, cashBalance: a?.balance ?? null, cashAvailable: a?.available ?? null };
    })));
  }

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
  /** Holdings (Orders service) plus cash (Cash service). */
  portfolio() {
    return forkJoin([this.http.get<OrdersPortfolio>(`${this.base}/orders/me/portfolio`), this.myCash()]).pipe(
      map(([p, cash]): Portfolio => ({
        currency: cash.account.currency,
        cashBalance: cash.account.balance,
        cashAvailable: cash.account.available,
        holdingsValue: p.holdingsValue,
        totalValue: cash.account.balance + p.holdingsValue,
        holdings: p.holdings,
        recentOrders: p.recentOrders,
      })));
  }
  placeOrder(o: PlaceOrder) { return this.http.post<FundOrder>(`${this.base}/orders/me`, o); }
  cancelOrder(id: number) { return this.http.post<FundOrder>(`${this.base}/orders/me/${id}/cancel`, {}); }
  allOrders(filter: { status?: FundOrderStatus | ''; search?: string } = {}) {
    return this.http.get<FundOrder[]>(`${this.base}/orders/admin/orders`, { params: this.params(filter) });
  }
  /** The order's saga log (cash steps orchestrated with the Cash service). */
  orderSaga(orderId: number) { return this.http.get<OrderSaga>(`${this.base}/orders/admin/orders/${orderId}/saga`); }
  /** Back-office overview from the KYC, Cash and Orders services. */
  dashboard() {
    return forkJoin([
      this.http.get<KycStats>(`${this.base}/kyc/admin/stats`),
      this.http.get<CashStats>(`${this.base}/cash/admin/stats`),
      this.http.get<OrdersDashboard>(`${this.base}/orders/admin/dashboard`),
    ]).pipe(map(([k, c, o]): BackOfficeDashboard => ({
      customers: k.customers,
      kycPending: k.kycPending,
      ordersPending: o.ordersPending,
      sagasNeedingAttention: o.sagasNeedingAttention,
      depositsPending: c.depositsPending,
      withdrawalsPending: c.withdrawalsPending,
      cashHeld: c.cashHeld,
      assetsUnderManagement: o.assetsUnderManagement,
      recentOrders: o.recentOrders,
      recentJobs: [...c.recentJobs, ...o.recentJobs].sort(newestFirst).slice(0, 6),
    })));
  }
  /** Job runs recorded in the Cash (ANB jobs) and Orders (APX sync) databases. */
  jobRuns() {
    return forkJoin([this.http.get<JobRun[]>(`${this.base}/cash/admin/jobs`), this.http.get<JobRun[]>(`${this.base}/orders/admin/jobs`)])
      .pipe(map(([c, o]) => [...c, ...o].sort(newestFirst)));
  }
}

/** Turns an API error (ProblemDetails / validation errors) into a readable message. */
export function errorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'Cannot reach the API. Is it running?';
    const body = err.error;
    if (body?.errors) return Object.values(body.errors as Record<string, string[]>).flat().join(' ');
    if (body?.title) return body.title;   // includes the rate-limit message: "Too many requests. Please try again in N seconds."
    if (err.status === 429) {
      const wait = Number(err.headers?.get('Retry-After'));
      return wait > 0 ? `Too many requests. Please try again in ${wait} seconds.` : 'Too many requests. Please wait a moment and try again.';
    }
    if (err.status === 502 || err.status === 503 || err.status === 504) return 'The service is starting up. Please retry in a moment.';
    return `${err.status} ${err.statusText}`;
  }
  return String(err);
}
