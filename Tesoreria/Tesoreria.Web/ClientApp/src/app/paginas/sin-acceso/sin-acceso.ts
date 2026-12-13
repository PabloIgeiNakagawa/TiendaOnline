import { Component } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';

@Component({
  selector: 'app-sin-acceso',
  imports: [MatButtonModule, MatIconModule],
  template: `
    <main class="acceso">
      <div class="tarjeta">
        <mat-icon class="icono">lock</mat-icon>
        <h1>Sin sesión en Tesorería</h1>
        <p>
          El backoffice no tiene login propio: la sesión se abre desde el panel de administración de
          la tienda, con el menú <strong>Tesorería</strong>. Volvé a entrar desde ahí.
        </p>
        <p class="detalle">
          Si ya venías de la tienda, la sesión pudo haber vencido. El enlace del menú te deja
          adentro de nuevo.
        </p>
        <button mat-stroked-button (click)="reintentar()">
          <mat-icon>refresh</mat-icon>
          Reintentar
        </button>
      </div>
    </main>
  `,
  styles: [
    `
      .acceso {
        min-height: 100vh;
        display: grid;
        place-items: center;
        padding: 1.5rem;
      }

      .tarjeta {
        max-width: 520px;
        display: flex;
        flex-direction: column;
        align-items: center;
        gap: 0.75rem;
        text-align: center;
        padding: 2.5rem 2rem;
        border-radius: 1.25rem;
        background: var(--mat-sys-surface-container-low);
        border: 1px solid var(--mat-sys-outline-variant);
      }

      .icono {
        font-size: 3rem;
        width: 3rem;
        height: 3rem;
        color: var(--mat-sys-primary);
      }

      h1 {
        margin: 0;
        font-size: 1.4rem;
      }

      p {
        margin: 0;
        color: var(--mat-sys-on-surface-variant);
        line-height: 1.5;
      }

      .detalle {
        font-size: 0.85rem;
      }
    `,
  ],
})
export class SinAcceso {
  protected reintentar(): void {
    window.location.reload();
  }
}
