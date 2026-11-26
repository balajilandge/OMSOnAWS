import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { APP_CONFIG, AuthStore, ReleaseTag } from '@oms/shared';
import { ChatWidget } from './chat';

@Component({
  selector: 'app-root',
  imports: [ChatWidget, ReleaseTag, RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/">{{ tenant.name }} <small>Investor portal</small></a>
      <nav>
        @if (auth.user()) {
          <a routerLink="/portfolio" routerLinkActive="active">Portfolio</a>
          <a routerLink="/funds" routerLinkActive="active">Funds</a>
          <a routerLink="/orders" routerLinkActive="active">Orders</a>
          <a routerLink="/cash" routerLinkActive="active">Cash</a>
        }
      </nav>
      @if (auth.user(); as u) {
        <span class="user">{{ u.fullName }} · {{ u.customerNumber }} <button class="btn" (click)="signOut()">Sign out</button></span>
      }
    </header>
    <main class="container">
      <router-outlet />
    </main>
    <app-chat />
    <oms-release />
  `,
})
export class App {
  protected readonly tenant = inject(APP_CONFIG).tenant;
  protected readonly auth = inject(AuthStore);
  private readonly router = inject(Router);

  signOut() {
    this.auth.signOut();
    void this.router.navigateByUrl('/login');
  }
}
