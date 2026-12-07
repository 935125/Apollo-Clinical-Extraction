/**
 * Root Angular application configuration.
 * Registers global browser error listeners, client-side routing, and the HttpClient
 * pipeline with the EMR session/CSRF interceptor.
 */
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { sessionInterceptor } from './emr/emr-api';

import { routes } from './app.routes';

/** Application-level providers bootstrapped in main.ts. */
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    // Attach sessionInterceptor so state-changing API requests include XSRF tokens and handle 401 session expiry.
    provideHttpClient(withInterceptors([sessionInterceptor]))
  ]
};
