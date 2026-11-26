import { ApplicationConfig, Injectable, InjectionToken, Type, inject, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import { bootstrapApplication } from '@angular/platform-browser';
import { RouterStateSnapshot, Routes, TitleStrategy, provideRouter, withComponentInputBinding } from '@angular/router';
import { authInterceptor } from './auth';

/** A SaaS tenant (client firm). Each tenant has its own portal URLs; the API is told the tenant via X-Oms-Tenant. */
export interface TenantConfig {
  code: string;
  name: string;
  /** Accent colour for the tenant's branding strip. */
  accent?: string;
}

/**
 * Runtime configuration from /config.json, so one build serves every tenant. On AWS each tenant's CloudFront
 * distribution serves its own config (config.<tenant>.json); the API is always same-origin (/api).
 */
export interface AppConfig {
  apiBaseUrl: string;
  /** Release id written by the deploy pipeline (absent locally). */
  release?: string;
  tenant: TenantConfig;
  /** Local development only: tenants that ?tenant=XXX may switch to. */
  tenants?: TenantConfig[];
  apps?: { onboarding?: string; customer?: string; backoffice?: string };
}

export const APP_CONFIG = new InjectionToken<AppConfig>('APP_CONFIG');

export function startApp(root: Type<unknown>, routes: Routes): void {
  fetch('config.json', { cache: 'no-store' })
    .then((r) => r.json() as Promise<AppConfig>)
    .then((config) => {
      applyTenant(config);
      const appConfig: ApplicationConfig = {
        providers: [
          provideBrowserGlobalErrorListeners(),
          provideHttpClient(withFetch(), withInterceptors([authInterceptor])),
          provideRouter(routes, withComponentInputBinding()),
          { provide: APP_CONFIG, useValue: config },
          { provide: TitleStrategy, useClass: TenantTitleStrategy },
        ],
      };
      return bootstrapApplication(root, appConfig);
    })
    .catch((err) => console.error(err));
}

/** Picks the tenant (locally ?tenant=ARC switches and is remembered for the tab) and applies its branding. */
function applyTenant(config: AppConfig): void {
  if (config.tenants?.length) {
    let wanted: string | null = new URLSearchParams(location.search).get('tenant');
    try {
      wanted = wanted ?? sessionStorage.getItem('oms.tenant');
    } catch { /* storage unavailable */ }
    const match = config.tenants.find((t) => t.code.toUpperCase() === wanted?.toUpperCase());
    if (match) {
      config.tenant = match;
      try { sessionStorage.setItem('oms.tenant', match.code); } catch { /* storage unavailable */ }
    }
  }
  document.documentElement.style.setProperty('--tenant-accent', config.tenant.accent ?? '#64748b');
  document.title = `${document.title} · ${config.tenant.name}`;
}

/** Page titles end with the tenant's name, e.g. "Portfolio · Al Rajhi Capital". */
@Injectable()
export class TenantTitleStrategy extends TitleStrategy {
  private readonly tenant = inject(APP_CONFIG).tenant;

  override updateTitle(snapshot: RouterStateSnapshot): void {
    const title = this.buildTitle(snapshot);
    document.title = title ? `${title} · ${this.tenant.name}` : this.tenant.name;
  }
}
