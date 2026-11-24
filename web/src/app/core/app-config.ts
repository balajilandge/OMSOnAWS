import { InjectionToken } from '@angular/core';

/** Runtime configuration loaded from /config.json, so one build can point at any API (local, API Gateway, ...). */
export interface AppConfig {
  apiBaseUrl: string;
}

export const APP_CONFIG = new InjectionToken<AppConfig>('APP_CONFIG');
