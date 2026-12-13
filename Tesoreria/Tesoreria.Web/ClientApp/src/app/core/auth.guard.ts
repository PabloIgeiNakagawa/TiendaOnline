import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/**
 * Puerta de entrada del panel: sin sesión del SSO no se renderiza ninguna
 * pantalla de dinero, se va a la página de acceso.
 */
export const authGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  return (await auth.asegurarSesion()) ? true : router.createUrlTree(['/sin-acceso']);
};
