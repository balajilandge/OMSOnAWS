import { Component, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService, errorMessage } from './api';
import { AuthStore } from './auth';
import { APP_CONFIG } from './config';
import { UserRole } from './models';

/** Coloured status pill; the CSS class is derived from the value (e.g. status-pending). */
@Component({
  selector: 'oms-badge',
  template: `<span class="badge" [class]="'badge status-' + value().toLowerCase()">{{ label() || value() }}</span>`,
})
export class Badge {
  readonly value = input.required<string>();
  readonly label = input<string>('');
}

/** Footer showing which release this portal is running (handy when testing deploys and rollbacks). */
@Component({
  selector: 'oms-release',
  template: `<footer class="release-tag">Release {{ release }}</footer>`,
})
export class ReleaseTag {
  protected readonly release = inject(APP_CONFIG).release ?? 'local';
}

/** Sign-in page shared by the portals. Route data supplies role, heading and where to go next. */
@Component({
  selector: 'oms-login',
  imports: [ReactiveFormsModule, RouterLink],
  template: `
    <div class="auth-card card">
      <h1>{{ heading() }}</h1>
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      <form [formGroup]="form" (ngSubmit)="submit()" class="stack">
        <label>Email <input type="email" formControlName="email" autocomplete="username" /></label>
        <label>Password <input type="password" formControlName="password" autocomplete="current-password" /></label>
        <button class="btn primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
      </form>
      @if (registerLink()) {
        <p class="muted small">New here? <a [routerLink]="registerLink()">Open an account</a></p>
      }
    </div>
  `,
})
export class LoginPage {
  private readonly api = inject(ApiService);
  private readonly store = inject(AuthStore);
  private readonly router = inject(Router);

  readonly role = input<UserRole>('Customer');
  readonly heading = input('Sign in');
  readonly home = input('/');
  readonly registerLink = input<string | null>(null);

  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  submit() {
    const { email, password } = this.form.getRawValue();
    this.busy.set(true);
    this.error.set('');
    this.api.login(email, password).subscribe({
      next: (session) => {
        this.busy.set(false);
        if (session.user.role !== this.role()) {
          this.error.set(this.role() === 'BackOffice' ? 'This portal is for back-office staff.' : 'Please use the back-office portal.');
          return;
        }
        this.store.signIn(session);
        void this.router.navigateByUrl(this.home());
      },
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }
}
