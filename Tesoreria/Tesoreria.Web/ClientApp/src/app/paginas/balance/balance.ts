import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { MonedaPipe } from '../../core/formato.pipes';
import { Balance } from '../../core/modelos';

@Component({
  selector: 'app-balance',
  imports: [MatCardModule, MatButtonModule, MatIconModule, MatProgressSpinnerModule, MonedaPipe],
  templateUrl: './balance.html',
  styleUrl: './balance.scss',
})
export class BalancePagina {
  private api = inject(ApiService);

  protected readonly cargando = signal(true);
  protected readonly fallo = signal<string | null>(null);
  protected readonly balance = signal<Balance | null>(null);

  constructor() {
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.fallo.set(null);

    try {
      this.balance.set(await firstValueFrom(this.api.balance()));
    } catch {
      this.fallo.set('No se pudo leer el balance del libro.');
    } finally {
      this.cargando.set(false);
    }
  }

  protected cuadrado(): boolean {
    const balance = this.balance();
    return balance ? Math.abs(balance.totalDebe - balance.totalHaber) < 0.005 : false;
  }
}
