import { Component, inject, signal } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { etiquetaOrigen } from '../../core/etiquetas';
import { FechaPipe, MonedaPipe } from '../../core/formato.pipes';
import { AsientoDetalle } from '../../core/modelos';

export interface DatosAsientoDialog {
  asientoId: number;
}

@Component({
  selector: 'app-asiento-dialog',
  imports: [
    MatDialogModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MonedaPipe,
    FechaPipe,
  ],
  templateUrl: './asiento-dialog.html',
})
export class AsientoDialog {
  protected readonly data = inject<DatosAsientoDialog>(MAT_DIALOG_DATA);
  private api = inject(ApiService);

  protected readonly asiento = signal<AsientoDetalle | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly etiquetaOrigen = etiquetaOrigen;

  constructor() {
    void this.cargar();
  }

  protected cuadra(): boolean {
    const asiento = this.asiento();
    return asiento ? Math.abs(asiento.totalDebe - asiento.totalHaber) < 0.005 : false;
  }

  private async cargar(): Promise<void> {
    try {
      this.asiento.set(await firstValueFrom(this.api.asiento(this.data.asientoId)));
    } catch {
      this.error.set('No se pudo leer el asiento.');
    }
  }
}
