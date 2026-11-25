import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthResponse, User, UserRole } from './models';

const STORAGE_KEY = 'oms.session';

/** The signed-in session for this portal (each portal is its own origin, so sessions are separate). */
@Injectable({ providedIn: 'root' })
export class AuthStore {
  private readonly state = signal<AuthResponse | null>(AuthStore.load());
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
    try { localStorage.removeItem(STORAGE_KEY); } catch { /* storage unavailable */ }
    this.state.set(null);
  }

  private save(s: AuthResponse) {
    try { localStorage.setItem(STORAGE_KEY, JSON.stringify(s)); } catch { /* storage unavailable */ }
    this.state.set(s);
  }

  private static load(): AuthResponse | null {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      return raw ? (JSON.parse(raw) as AuthResponse) : null;
    } catch {
      return null;
    }
  }
}

/** Adds the bearer token; on 401 for a signed-in user, signs out and returns to the login page. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(AuthStore);
  const router = inject(Router);
  const token = store.token();
  const request = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
  return next(request).pipe(
    catchError((err: unknown) => {
      if (err instanceof HttpErrorResponse && err.status === 401 && token) {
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
