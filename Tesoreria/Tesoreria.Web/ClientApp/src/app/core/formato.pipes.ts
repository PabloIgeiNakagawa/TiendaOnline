import { Pipe, PipeTransform } from '@angular/core';

const formatoMoneda = new Intl.NumberFormat('es-AR', {
  style: 'currency',
  currency: 'ARS',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

const formatoFecha = new Intl.DateTimeFormat('es-AR', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
});

const formatoFechaHora = new Intl.DateTimeFormat('es-AR', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
});

/** Importes del ledger: pesos con dos decimales, cultura es-AR fija. */
@Pipe({ name: 'moneda' })
export class MonedaPipe implements PipeTransform {
  transform(valor: number | null | undefined): string {
    return valor == null ? '—' : formatoMoneda.format(valor);
  }
}

/** Fechas del ledger (llegan ISO del server). */
@Pipe({ name: 'fecha' })
export class FechaPipe implements PipeTransform {
  transform(valor: string | Date | null | undefined): string {
    return valor ? formatoFecha.format(new Date(valor)) : '—';
  }
}

/** Fechas con hora para lotes importados y posiciones. */
@Pipe({ name: 'fechaHora' })
export class FechaHoraPipe implements PipeTransform {
  transform(valor: string | Date | null | undefined): string {
    return valor ? formatoFechaHora.format(new Date(valor)) : '—';
  }
}
