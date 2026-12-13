import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { firstValueFrom, forkJoin } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { etiquetaOrigen } from '../../core/etiquetas';
import { FechaHoraPipe, FechaPipe, MonedaPipe } from '../../core/formato.pipes';
import { AsientoResumen, Balance, ResumenConciliacion } from '../../core/modelos';

@Component({
  selector: 'app-panel',
  imports: [
    RouterLink,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MonedaPipe,
    FechaPipe,
    FechaHoraPipe,
  ],
  templateUrl: './panel.html',
  styleUrl: './panel.scss',
})
export class Panel {
  private api = inject(ApiService);

  protected readonly cargando = signal(true);
  protected readonly fallo = signal<string | null>(null);
  protected readonly balance = signal<Balance | null>(null);
  protected readonly conciliacion = signal<ResumenConciliacion | null>(null);
  protected readonly asientos = signal<AsientoResumen[]>([]);
  protected readonly etiquetaOrigen = etiquetaOrigen;
  protected readonly hoy = new Date();

  constructor() {
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.fallo.set(null);

    try {
      const [balance, conciliacion, asientos] = await firstValueFrom(
        forkJoin([this.api.balance(), this.api.resumenConciliacion(), this.api.asientos()]),
      );

      this.balance.set(balance);
      this.conciliacion.set(conciliacion);
      this.asientos.set(asientos.slice(0, 8));
    } catch {
      this.fallo.set('No se pudo leer el estado del libro. Reintentá en unos segundos.');
    } finally {
      this.cargando.set(false);
    }
  }

  protected cuadrado(): boolean {
    const balance = this.balance();
    return balance ? Math.abs(balance.totalDebe - balance.totalHaber) < 0.005 : false;
  }
}
