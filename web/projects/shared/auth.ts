import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { APP_CONFIG } from './config';
import { AuthResponse, User, UserRole } from './models';

/** The signed-in session for this portal and tenant (each portal is its own origin; tenants never share a session). */
@Injectable({ providedIn: 'root' })
export class AuthStore {
  private readonly key = `oms.session.${inject(APP_CONFIG).tenant.code}`;
  private readonly state = signal<AuthResponse | null>(this.load());
  readonly user = computed(() => this.state()?.user ?? null);

  token(): string | null {
    const s = this.state();
    return s && new Date(s.expiresAt) > new Date() ? s.token : null;
  }

  signIn(session: AuthResponse) {
    this.save(session);
  }

  updateUser(user: User) {
    const s = this.state();
    if (s) this.save({ ...s, user });
  }

  signOut() {
    try { localStorage.removeItem(this.key); } catch { /* storage unavailable */ }
    this.state.set(null);
  }

  private save(s: AuthResponse) {
    try { localStorage.setItem(this.key, JSON.stringify(s)); } catch { /* storage unavailable */ }
    this.state.set(s);
  }

  private load(): AuthResponse | null {
    try {
      const raw = localStorage.getItem(this.key);
      return raw ? (JSON.parse(raw) as AuthResponse) : null;
    } catch {
      return null;
    }
  }
}

/**
 * API calls carry the tenant (X-Oms-Tenant; on AWS CloudFront also sets it from the URL) and the bearer token.
 * On 401/403 for a signed-in user (expired, or a sign-in from another tenant), signs out and returns to the login page.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(AuthStore);
  const router = inject(Router);
  const config = inject(APP_CONFIG);
  const token = store.token();
  const headers: Record<string, string> = {};
  if (req.url.startsWith(config.apiBaseUrl)) headers['X-Oms-Tenant'] = config.tenant.code;
  if (token) headers['Authorization'] = `Bearer ${token}`;
  return next(req.clone({ setHeaders: headers })).pipe(
    catchError((err: unknown) => {
      if (err instanceof HttpErrorResponse && (err.status === 401 || err.status === 403) && token) {
        store.signOut();
        void router.navigate(['/login']);
      }
      return throwError(() => err);
    }),
  );
};

export function requireRole(role: UserRole): CanActivateFn {
  return () => {
    const store = inject(AuthStore);
    return store.token() && store.user()?.role === role ? true : inject(Router).createUrlTree(['/login']);
  };
}
