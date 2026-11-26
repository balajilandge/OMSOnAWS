import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { APP_CONFIG, ApiService, AuthStore, LoginResult, MfaChallenge, OtpStep, errorMessage, toSession } from '@oms/shared';

/** Step 1: create the login. Steps 2-3 (KYC details, review) follow. */
@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, OtpStep],
  template: `
    <section class="hero">
      <h1>Invest with {{ tenantName }}</h1>
      <p>Open your investment account in three steps. It takes about five minutes.</p>
    </section>
    <div class="steps">
      <span class="step current">1. Create login</span><span class="step">2. Your details (KYC)</span><span class="step">3. Review</span>
    </div>

    <div class="card auth-card">
      @if (mfa(); as c) {
        <h2>Verify your mobile number</h2>
        <oms-otp-step [challenge]="c" (verified)="verified($event)" />
      } @else {
      <h2>Create your login</h2>
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      <form [formGroup]="form" (ngSubmit)="submit()" class="stack">
        <label>Full name (as on your ID) <input formControlName="fullName" autocomplete="name" /></label>
        <label>Email <input type="email" formControlName="email" autocomplete="email" /></label>
        <label>Mobile (for sign-in codes) <input formControlName="phone" autocomplete="tel" placeholder="+9665XXXXXXXX" /></label>
        <label>Password (8+ characters) <input type="password" formControlName="password" autocomplete="new-password" /></label>
        <button class="btn primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Creating…' : 'Create login and continue' }}</button>
      </form>
      <p class="muted small">Already started? <a routerLink="/login">Continue your application</a></p>
      }
    </div>
  `,
})
export class Register {
  protected readonly tenantName = inject(APP_CONFIG).tenant.name;
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);

  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly mfa = signal<MfaChallenge | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    fullName: ['', [Validators.required, Validators.maxLength(200)]],
    email: ['', [Validators.required, Validators.email]],
    phone: ['', [Validators.required, Validators.pattern(/^\+[1-9]\d{7,14}$/)]],
    password: ['', [Validators.required, Validators.minLength(8)]],
  });

  constructor() {
    if (this.auth.token() && this.auth.user()?.role === 'Customer') void this.router.navigateByUrl('/kyc');
  }

  submit() {
    const v = this.form.getRawValue();
    this.busy.set(true);
    this.error.set('');
    this.api.register({ ...v, phone: v.phone.trim() }).subscribe({
      next: (r) => { this.busy.set(false); this.mfa.set(r.mfa); },   // code sent to the mobile number
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  verified(r: LoginResult) {
    this.auth.signIn(toSession(r));
    void this.router.navigateByUrl('/kyc');
  }
}
