import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { claseEstado, etiquetaEstado } from '../../core/etiquetas';
import { FechaHoraPipe, FechaPipe, MonedaPipe } from '../../core/formato.pipes';
import {
  FormatoCsv,
  ResultadoArqueo,
  ResultadoConciliacion,
  ResultadoImportacion,
  ResumenConciliacion,
} from '../../core/modelos';

@Component({
  selector: 'app-conciliacion',
  imports: [
    FormsModule,
    MatCardModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
    MonedaPipe,
    FechaPipe,
    FechaHoraPipe,
  ],
  templateUrl: './conciliacion.html',
  styleUrl: './conciliacion.scss',
})
export class Conciliacion {
  private api = inject(ApiService);
  private snackBar = inject(MatSnackBar);

  protected readonly cargando = signal(true);
  protected readonly fallo = signal<string | null>(null);
  protected readonly resumen = signal<ResumenConciliacion | null>(null);

  // Importación de extractos
  protected formato: FormatoCsv = 'mercadoPago';
  protected archivo: File | null = null;
  protected readonly importando = signal(false);
  protected readonly resultadoImport = signal<ResultadoImportacion | null>(null);

  // Matching
  protected readonly conciliando = signal(false);
  protected readonly resultadoConciliacion = signal<ResultadoConciliacion | null>(null);

  // Arqueo de caja
  protected arqueoFecha = new Date().toLocaleDateString('en-CA');
  protected arqueoMonto: number | null = null;
  protected arqueoObservacion = '';
  protected readonly registrandoArqueo = signal(false);
  protected readonly resultadoArqueo = signal<ResultadoArqueo | null>(null);

  protected readonly etiquetaEstado = etiquetaEstado;
  protected readonly claseEstado = claseEstado;

  constructor() {
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.fallo.set(null);

    try {
      this.resumen.set(await firstValueFrom(this.api.resumenConciliacion()));
    } catch {
      this.fallo.set('No se pudo leer el estado de la conciliación.');
    } finally {
      this.cargando.set(false);
    }
  }

  protected elegirArchivo(evento: Event): void {
    const input = evento.target as HTMLInputElement;
    this.archivo = input.files?.[0] ?? null;
    this.resultadoImport.set(null);
  }

  protected async importar(): Promise<void> {
    if (!this.archivo) return;

    this.importando.set(true);
    this.resultadoImport.set(null);

    try {
      const resultado = await firstValueFrom(this.api.importarCsv(this.formato, this.archivo));
      this.resultadoImport.set(resultado);

      if (resultado.archivoDuplicado) {
        this.avisar('El archivo ya había sido importado: no se duplicó nada.');
      } else {
        this.avisar(
          `Lote importado: ${resultado.filasImportadas} filas, ${resultado.filasDuplicadas} duplicadas.`,
        );
      }

      await this.cargar();
    } catch (error) {
      const respuesta = error instanceof HttpErrorResponse ? error.error : null;

      if (respuesta && Array.isArray(respuesta.errores)) {
        // Lote inválido: la API devuelve el detalle línea por línea y no grabó nada.
        this.resultadoImport.set(respuesta as ResultadoImportacion);
      } else {
        this.avisar(respuesta?.error ?? 'No se pudo importar el archivo.', true);
      }
    } finally {
      this.importando.set(false);
    }
  }

  protected async conciliar(): Promise<void> {
    this.conciliando.set(true);

    try {
      const resultado = await firstValueFrom(this.api.conciliar());
      this.resultadoConciliacion.set(resultado);
      this.avisar(
        `Matching: ${resultado.conciliados} conciliados, ${resultado.conDiferencia} con diferencia, ` +
          `${resultado.ambiguos} ambiguos, ${resultado.sinMatch} sin match.`,
      );
      await this.cargar();
    } catch {
      this.avisar('No se pudo correr el matching.', true);
    } finally {
      this.conciliando.set(false);
    }
  }

  protected async registrarArqueo(): Promise<void> {
    if (!this.arqueoFecha || this.arqueoMonto == null) return;

    this.registrandoArqueo.set(true);
    this.resultadoArqueo.set(null);

    try {
      const resultado = await firstValueFrom(
        this.api.registrarArqueo({
          fecha: this.arqueoFecha,
          montoContado: this.arqueoMonto,
          observacion: this.arqueoObservacion.trim() || null,
        }),
      );

      this.resultadoArqueo.set(resultado);
      this.avisar(
        resultado.conciliado
          ? 'Arqueo registrado y conciliado contra el saldo de caja.'
          : `Arqueo registrado con una diferencia de ${resultado.diferencia}.`,
        !resultado.conciliado,
      );
      await this.cargar();
    } catch (error) {
      const respuesta = error instanceof HttpErrorResponse ? error.error : null;
      this.avisar(respuesta?.error ?? 'No se pudo registrar el arqueo.', true);
    } finally {
      this.registrandoArqueo.set(false);
    }
  }

  private avisar(mensaje: string, error = false): void {
    this.snackBar.open(mensaje, 'Cerrar', {
      duration: error ? 7000 : 4500,
      panelClass: error ? 'snack-error' : 'snack-ok',
    });
  }
}
