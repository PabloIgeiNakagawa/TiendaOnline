import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { etiquetaOrigen } from '../../core/etiquetas';
import { FechaPipe, MonedaPipe } from '../../core/formato.pipes';
import { AsientoResumen } from '../../core/modelos';
import { AsientoDialog } from './asiento-dialog';

@Component({
  selector: 'app-libro-mayor',
  imports: [
    FormsModule,
    MatCardModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MonedaPipe,
    FechaPipe,
  ],
  templateUrl: './libro-mayor.html',
  styleUrl: './libro-mayor.scss',
})
export class LibroMayor {
  private api = inject(ApiService);
  private dialog = inject(MatDialog);

  protected readonly cargando = signal(true);
  protected readonly fallo = signal<string | null>(null);
  protected readonly asientos = signal<AsientoResumen[]>([]);
  protected readonly etiquetaOrigen = etiquetaOrigen;

  protected desde = '';
  protected hasta = '';

  constructor() {
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.fallo.set(null);

    try {
      this.asientos.set(
        await firstValueFrom(this.api.asientos(this.desde || undefined, this.hasta || undefined)),
      );
    } catch {
      this.fallo.set('No se pudo leer el libro mayor.');
    } finally {
      this.cargando.set(false);
    }
  }

  protected limpiar(): void {
    this.desde = '';
    this.hasta = '';
    void this.cargar();
  }

  protected totalListado(): number {
    return this.asientos().reduce((acumulado, asiento) => acumulado + asiento.total, 0);
  }

  protected abrir(asiento: AsientoResumen): void {
    this.dialog.open(AsientoDialog, {
      data: { asientoId: asiento.asientoId },
      width: '780px',
      maxWidth: '95vw',
      autoFocus: false,
    });
  }
}
