import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService, errorMessage } from '@oms/shared';

/** Step 2: KYC details. Shown again (pre-filled) if a previous application was rejected. */
@Component({
  selector: 'app-kyc-form',
  imports: [ReactiveFormsModule],
  template: `
    <div class="steps">
      <span class="step done">1. Create login</span><span class="step current">2. Your details (KYC)</span><span class="step">3. Review</span>
    </div>

    @if (rejectedNotes()) {
      <div class="alert error"><strong>Your previous application was not approved:</strong> {{ rejectedNotes() }}<br />Correct your details and submit again.</div>
    }
    @if (error()) { <div class="alert error">{{ error() }}</div> }

    @if (ready()) {
      <form class="card grid-2" [formGroup]="form" (ngSubmit)="submit()">
        <h2 class="span-2">Know Your Customer</h2>
        <label>National ID / Iqama number <input formControlName="nationalId" /></label>
        <label>Date of birth <input type="date" formControlName="dateOfBirth" /></label>
        <label>Nationality <input formControlName="nationality" /></label>
        <label>Occupation <input formControlName="occupation" /></label>
        <label class="span-2">Residential address <input formControlName="address" /></label>
        <label>Source of funds
          <select formControlName="sourceOfFunds">
            @for (s of sources; track s) { <option [value]="s">{{ s }}</option> }
          </select>
        </label>
        <label>Annual income (SAR) <input type="number" min="0" formControlName="annualIncome" /></label>
        <label class="check span-2"><input type="checkbox" formControlName="confirm" /> I confirm these details are true and complete.</label>
        <div class="actions span-2">
          <button class="btn primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Submitting…' : 'Submit for review' }}</button>
        </div>
      </form>
    }
  `,
})
export class KycForm {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  protected readonly sources = ['Salary', 'Business income', 'Investments', 'Inheritance', 'Savings', 'Other'];
  protected readonly ready = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly rejectedNotes = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    nationalId: ['', [Validators.required, Validators.maxLength(30)]],
    dateOfBirth: ['', Validators.required],
    nationality: ['Saudi Arabia', Validators.required],
    occupation: ['', Validators.required],
    address: ['', Validators.required],
    sourceOfFunds: ['Salary', Validators.required],
    annualIncome: [0, [Validators.required, Validators.min(0)]],
    confirm: [false, Validators.requiredTrue],
  });

  constructor() {
    this.api.myKyc().subscribe({
      next: (k) => {
        if (k.kycStatus === 'Pending' || k.kycStatus === 'Approved') { void this.router.navigateByUrl('/status'); return; }
        if (k.kycStatus === 'Rejected' && k.application) {
          this.rejectedNotes.set(k.application.reviewNotes);
          const a = k.application;
          this.form.patchValue({ nationalId: a.nationalId, dateOfBirth: a.dateOfBirth, nationality: a.nationality, occupation: a.occupation,
            address: a.address, sourceOfFunds: a.sourceOfFunds, annualIncome: a.annualIncome });
        }
        this.ready.set(true);
      },
      error: (e) => { this.error.set(errorMessage(e)); this.ready.set(true); },
    });
  }

  submit() {
    const { confirm: _confirm, ...v } = this.form.getRawValue();
    this.busy.set(true);
    this.error.set('');
    this.api.submitKyc(v).subscribe({
      next: () => void this.router.navigateByUrl('/status'),
      error: (e) => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }
}
