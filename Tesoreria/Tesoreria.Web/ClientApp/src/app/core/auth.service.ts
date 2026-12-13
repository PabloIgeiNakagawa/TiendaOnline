import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { UsuarioSesion } from './modelos';

/**
 * Sesión del backoffice. No hay login local: la cookie la abre el SSO firmado
 * de la tienda y acá solo se consulta quién entró (/api/auth/me). Sin sesión
 * válida no hay usuario y las rutas del panel redirigen a /sin-acceso.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private http = inject(HttpClient);

  readonly usuario = signal<UsuarioSesion | null>(null);
  private consultada = false;

  /** Resuelve la sesión una sola vez por carga de la app. */
  async asegurarSesion(): Promise<boolean> {
    if (!this.consultada) {
      this.consultada = true;
      try {
        this.usuario.set(await firstValueFrom(this.http.get<UsuarioSesion>('/api/auth/me')));
      } catch {
        this.usuario.set(null);
      }
    }

    return this.usuario() !== null;
  }

  async cerrarSesion(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/auth/logout', {}));
    } finally {
      this.usuario.set(null);
      this.consultada = true;
    }
  }
}
