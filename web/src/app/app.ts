import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/dashboard">OMS</a>
      <nav>
        <a routerLink="/dashboard" routerLinkActive="active">Dashboard</a>
        <a routerLink="/orders" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: false }">Orders</a>
        <a routerLink="/products" routerLinkActive="active">Products</a>
        <a routerLink="/customers" routerLinkActive="active">Customers</a>
      </nav>
      <a class="btn primary" routerLink="/orders/new">+ New order</a>
    </header>
    <main class="container">
      <router-outlet />
    </main>
  `,
})
export class App {}
