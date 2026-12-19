import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { AuthService } from '../core/auth.service';

@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatToolbarModule,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
  ],
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class Shell {
  protected readonly auth = inject(AuthService);
  private router = inject(Router);

  /** Link al panel admin de la tienda (la URL base sale de /api/auth/me). */
  protected get tiendaAdminUrl(): string {
    const base = this.auth.usuario()?.tiendaUrl;
    return base ? `${base}/admin` : '';
  }

  protected async salir(): Promise<void> {
    await this.auth.cerrarSesion();
    await this.router.navigate(['/sin-acceso']);
  }
}
