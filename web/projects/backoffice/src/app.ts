import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthStore, ReleaseTag } from '@oms/shared';

@Component({
  selector: 'app-root',
  imports: [ReleaseTag, RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/">OMS <small>Back office</small></a>
      <nav>
        @if (auth.user()) {
          <a routerLink="/dashboard" routerLinkActive="active">Dashboard</a>
          <a routerLink="/kyc" routerLinkActive="active">KYC</a>
          <a routerLink="/customers" routerLinkActive="active">Customers</a>
          <a routerLink="/orders" routerLinkActive="active">Fund orders</a>
          <a routerLink="/cash" routerLinkActive="active">Cash</a>
          <a routerLink="/funds" routerLinkActive="active">Funds</a>
          <a routerLink="/jobs" routerLinkActive="active">Batch jobs</a>
        }
      </nav>
      @if (auth.user(); as u) {
        <span class="user">{{ u.fullName }} <button class="btn" (click)="signOut()">Sign out</button></span>
      }
    </header>
    <main class="container">
      <router-outlet />
    </main>
    <oms-release />
  `,
})
export class App {
  protected readonly auth = inject(AuthStore);
  private readonly router = inject(Router);

  signOut() {
    this.auth.signOut();
    void this.router.navigateByUrl('/login');
  }
}
