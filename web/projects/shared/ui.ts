import { Component, OnDestroy, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService, errorMessage } from './api';
import { AuthStore } from './auth';
import { APP_CONFIG } from './config';
import { AuthResponse, LoginResult, MfaChallenge, UserRole } from './models';

/** Turns a completed LoginResult into the session the AuthStore keeps. */
export function toSession(r: LoginResult): AuthResponse {
  return { token: r.token!, expiresAt: r.expiresAt!, user: r.user! };
}

/** Second sign-in step: the 6-digit code sent by SMS, with resend (rate-limited by the API). */
@Component({
  selector: 'oms-otp-step',
  imports: [ReactiveFormsModule],
  template: `
    <div class="stack">
      <p>We sent a 6-digit code to <strong>{{ current().maskedPhone }}</strong>.
        {{ current().purpose === 'PhoneVerification' ? 'Enter it to verify your mobile number.' : 'Enter it to finish signing in.' }}</p>
      @if (current().testCode) {
        <div class="alert info small">Test environment (simulated SMS): the code is <strong>{{ current().testCode }}</strong>.</div>
      }
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      <form [formGroup]="form" (ngSubmit)="verify()" class="stack">
        <label>One-time code
          <input formControlName="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" placeholder="••••••" />
        </label>
        <button class="btn primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Checking…' : 'Verify' }}</button>
      </form>
      <p class="muted small">
        @if (wait() > 0) { You can request a new code in {{ wait() }} s. }
        @else { Didn't get it? <button class="btn link" type="button" (click)="resend()">Send a new code</button> }
      </p>
    </div>
  `,
})
export class OtpStep implements OnDestroy {
  private readonly api = inject(ApiService);
  readonly challenge = input.required<MfaChallenge>();
  readonly verified = output<LoginResult>();

  protected readonly current = signal<MfaChallenge>({} as MfaChallenge);
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly wait = signal(0);
  private timer?: ReturnType<typeof setInterval>;
  protected readonly form = inject(FormBuilder).nonNullable.group({ code: ['', [Validators.required, Validators.pattern(/^\d{6}$/)]] });

  ngOnInit() { this.start(this.challenge()); }
  ngOnDestroy() { clearInterval(this.timer); }

  private start(c: MfaChallenge) {
    this.current.set(c);
    this.wait.set(c.resendAfterSeconds);
    clearInterval(this.timer);
    this.timer = setInterval(() => this.wait.update((w) => Math.max(0, w - 1)), 1000);
  }

  verify() {
    this.busy.set(true);
    this.error.set('');
    this.api.verifyOtp(this.current().challengeId, this.form.getRawValue().code).subscribe({
      next: (r) => { this.busy.set(false); this.verified.emit(r); },
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  resend() {
    this.error.set('');
    this.api.resendOtp(this.current().challengeId).subscribe({
      next: (c) => { this.form.reset(); this.start(c); },
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
}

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
  imports: [ReactiveFormsModule, RouterLink, OtpStep],
  template: `
    <div class="auth-card card">
      <h1>{{ heading() }}</h1>
      @if (mfa(); as c) {
        <oms-otp-step [challenge]="c" (verified)="done($event)" />
        <p class="muted small"><button class="btn link" type="button" (click)="mfa.set(null)">Use a different account</button></p>
      } @else {
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      <form [formGroup]="form" (ngSubmit)="submit()" class="stack">
        <label>Email <input type="email" formControlName="email" autocomplete="username" /></label>
        <label>Password <input type="password" formControlName="password" autocomplete="current-password" /></label>
        <button class="btn primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
      </form>
      @if (registerLink()) {
        <p class="muted small">New here? <a [routerLink]="registerLink()">Open an account</a></p>
      }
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
  protected readonly mfa = signal<MfaChallenge | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  submit() {
    const { email, password } = this.form.getRawValue();
    this.busy.set(true);
    this.error.set('');
    this.api.login(email, password).subscribe({
      next: (r) => {
        this.busy.set(false);
        if (r.mfa) this.mfa.set(r.mfa);   // sign-in MFA: the code was sent by SMS
        else this.done(r);
      },
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  protected done(r: LoginResult) {
    this.mfa.set(null);
    if (r.user?.role !== this.role()) {
      this.error.set(this.role() === 'BackOffice' ? 'This portal is for back-office staff.' : 'Please use the back-office portal.');
      return;
    }
    this.store.signIn(toSession(r));
    void this.router.navigateByUrl(this.home());
  }
}
