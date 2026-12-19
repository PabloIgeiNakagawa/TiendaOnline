export interface UsuarioSesion {
  usuarioId: number;
  nombre: string;
  email: string;
  rol: string;
  tiendaUrl: string;
}

export interface AsientoResumen {
  asientoId: number;
  fecha: string;
  descripcion: string;
  origen: string;
  total: number;
  cantidadLineas: number;
}

export interface LineaAsiento {
  cuentaId: number;
  cuentaCodigo: string;
  cuentaNombre: string;
  debe: number;
  haber: number;
}

export interface AsientoDetalle {
  asientoId: number;
  fecha: string;
  descripcion: string;
  origen: string;
  referenciaExterna: string | null;
  creadoPor: string | null;
  lineas: LineaAsiento[];
  totalDebe: number;
  totalHaber: number;
}

export interface SaldoCuenta {
  codigo: string;
  nombre: string;
  tipo: string;
  debe: number;
  haber: number;
  saldo: number;
}

export interface Balance {
  cuentas: SaldoCuenta[];
  totalDebe: number;
  totalHaber: number;
}

export type FormatoCsv = 'mercadoPago' | 'banco';

export interface ErrorCsv {
  linea: number;
  detalle: string;
}

export interface MovimientoExterno {
  movimientoExternoId: number;
  origen: string;
  fecha: string;
  monto: number;
  referenciaExterna: string | null;
  descripcion: string | null;
  estado: string;
  pagoRegistradoId: number | null;
  montoEsperado: number | null;
  diferencia: number | null;
  cuentaSugerida: string | null;
}

export interface ImportacionResumen {
  importacionId: number;
  formato: string;
  nombreArchivo: string;
  importadoEn: string;
  filasLeidas: number;
  filasImportadas: number;
  filasDuplicadas: number;
}

export interface ResumenConciliacion {
  movimientos: MovimientoExterno[];
  importaciones: ImportacionResumen[];
  pendientes: number;
  conciliados: number;
  conDiferencia: number;
  ambiguos: number;
  totalDiferencias: number;
}

export interface ResultadoImportacion {
  importado: boolean;
  archivoDuplicado: boolean;
  importacionId: number | null;
  filasLeidas: number;
  filasImportadas: number;
  filasDuplicadas: number;
  errores: ErrorCsv[];
}

export interface ResultadoConciliacion {
  conciliados: number;
  conDiferencia: number;
  ambiguos: number;
  sinMatch: number;
}

export interface ResultadoArqueo {
  movimientoExternoId: number;
  saldoEsperado: number;
  montoContado: number;
  diferencia: number;
  conciliado: boolean;
  cuentaSugerida: string | null;
}

export interface RegistrarArqueo {
  fecha: string;
  montoContado: number;
  observacion: string | null;
}
