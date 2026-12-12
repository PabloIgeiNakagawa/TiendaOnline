using Tesoreria.Domain.Exceptions;

namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Línea de un asiento: un importe en Debe o en Haber contra una cuenta.
    /// Los helpers Debe/Haber redondean a dos decimales y rechazan importes no
    /// positivos: una línea en cero no aporta información y esconde errores.
    /// </summary>
    public class LineaAsiento
    {
        public int LineaAsientoId { get; set; }

        public int AsientoId { get; set; }
        public Asiento Asiento { get; set; } = null!;

        public int CuentaId { get; set; }
        public Cuenta Cuenta { get; set; } = null!;

        public decimal Debe { get; set; }

        public decimal Haber { get; set; }

        public static LineaAsiento AlDebe(int cuentaId, decimal monto)
            => Crear(cuentaId, monto, esDebe: true);

        public static LineaAsiento AlHaber(int cuentaId, decimal monto)
            => Crear(cuentaId, monto, esDebe: false);

        private static LineaAsiento Crear(int cuentaId, decimal monto, bool esDebe)
        {
            if (cuentaId <= 0)
                throw new AsientoInvalidoException("La línea necesita una cuenta válida.");

            var importe = decimal.Round(monto, 2);
            if (importe <= 0)
                throw new AsientoInvalidoException("El importe de la línea debe ser mayor a cero.");

            return new LineaAsiento
            {
                CuentaId = cuentaId,
                Debe = esDebe ? importe : 0m,
                Haber = esDebe ? 0m : importe
            };
        }
    }
}
