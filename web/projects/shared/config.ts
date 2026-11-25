import { ApplicationConfig, InjectionToken, Type, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import { bootstrapApplication } from '@angular/platform-browser';
import { Routes, provideRouter, withComponentInputBinding } from '@angular/router';
import { authInterceptor } from './auth';

/**
 * Runtime configuration from /config.json, so one build runs anywhere. The deploy pipeline writes the real
 * portal URLs; the API is always same-origin (/api), routed by CloudFront on AWS and the dev-server proxy locally.
 */
export interface AppConfig {
  apiBaseUrl: string;
  /** Release id written by the deploy pipeline (absent locally). */
  release?: string;
  apps?: { onboarding?: string; customer?: string; backoffice?: string };
}

export const APP_CONFIG = new InjectionToken<AppConfig>('APP_CONFIG');

export function startApp(root: Type<unknown>, routes: Routes): void {
  fetch('config.json', { cache: 'no-store' })
    .then((r) => r.json() as Promise<AppConfig>)
    .then((config) => {
      const appConfig: ApplicationConfig = {
        providers: [
          provideBrowserGlobalErrorListeners(),
          provideHttpClient(withFetch(), withInterceptors([authInterceptor])),
          provideRouter(routes, withComponentInputBinding()),
          { provide: APP_CONFIG, useValue: config },
        ],
      };
      return bootstrapApplication(root, appConfig);
    })
    .catch((err) => console.error(err));
}
