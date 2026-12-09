import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [provideBrowserGlobalErrorListeners(), provideHttpClient(withInterceptors([
    // O servidor só aceita alterações com este cabeçalho (proteção contra pedidos forjados por outros sites).
    (request, next) => next(request.clone({ setHeaders: { 'X-AMRH': '1' } })),
  ])), provideRouter(routes, withComponentInputBinding())],
};
