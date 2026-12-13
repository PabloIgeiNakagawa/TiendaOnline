import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';

/**
 * Sesión vencida en medio del panel: la API responde 401 y el backoffice vuelve
 * a la pantalla de acceso en vez de mostrar errores de dinero sin contexto.
 */
export const sesionInterceptor: HttpInterceptorFn = (req, next) => {
  const router = inject(Router);

  return next(req).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        !req.url.startsWith('/api/auth/')
      ) {
        void router.navigate(['/sin-acceso']);
      }

      return throwError(() => error);
    }),
  );
};
