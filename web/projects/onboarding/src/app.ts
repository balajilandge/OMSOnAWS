import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { APP_CONFIG, AuthStore, ReleaseTag } from '@oms/shared';

@Component({
  selector: 'app-root',
  imports: [ReleaseTag, RouterOutlet, RouterLink],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/">{{ tenant.name }} <small>Account opening</small></a>
      <nav></nav>
      @if (auth.user(); as u) {
        <span class="user">{{ u.fullName }} <button class="btn" (click)="signOut()">Sign out</button></span>
      } @else {
        <a class="btn" routerLink="/login">Continue application</a>
      }
    </header>
    <main class="container narrow">
      <router-outlet />
    </main>
    <oms-release />
  `,
  styles: `.narrow { max-width: 760px; }`,
})
export class App {
  protected readonly tenant = inject(APP_CONFIG).tenant;
  protected readonly auth = inject(AuthStore);
  private readonly router = inject(Router);

  signOut() {
    this.auth.signOut();
    void this.router.navigateByUrl('/');
  }
}
