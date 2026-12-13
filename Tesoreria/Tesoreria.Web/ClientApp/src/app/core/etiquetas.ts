/**
 * Estado de un movimiento externo de conciliación tal como lo devuelve la API,
 * con su etiqueta legible y el tono visual del chip.
 */
export function etiquetaEstado(estado: string): string {
  switch (estado) {
    case 'Pendiente':
      return 'Pendiente';
    case 'Conciliado':
      return 'Conciliado';
    case 'ConDiferencia':
      return 'Con diferencia';
    case 'Ambiguo':
      return 'Ambiguo';
    default:
      return estado;
  }
}

export function claseEstado(estado: string): string {
  switch (estado) {
    case 'Conciliado':
      return 'chip chip-ok';
    case 'ConDiferencia':
      return 'chip chip-alerta';
    case 'Ambiguo':
      return 'chip chip-ambiguo';
    default:
      return 'chip chip-pendiente';
  }
}

/** Origen del evento/asiento con etiqueta corta para las tablas. */
export function etiquetaOrigen(origen: string): string {
  switch (origen) {
    case 'pago.aprobado':
      return 'Pago aprobado';
    case 'pago.reembolsado':
      return 'Reembolso';
    case 'arqueo':
      return 'Arqueo';
    default:
      return origen;
  }
}
