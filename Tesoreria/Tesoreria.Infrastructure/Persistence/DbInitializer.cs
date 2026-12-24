using Tesoreria.Domain.Entities;

namespace Tesoreria.Infrastructure.Persistence
{
    /// <summary>
    /// Semilla idempotente del plan de cuentas: inserta solo los códigos que
    /// faltan. Las cuentas no se borran (tienen historia); se desactivan.
    /// </summary>
    public static class DbInitializer
    {
        private static readonly (string Codigo, string Nombre, TipoCuenta Tipo)[] PlanDeCuentas =
        {
            (CodigosCuenta.Caja, "Caja", TipoCuenta.Activo),
            (CodigosCuenta.Banco, "Banco", TipoCuenta.Activo),
            (CodigosCuenta.MercadoPagoACobrar, "MercadoPago a cobrar", TipoCuenta.Activo),
            (CodigosCuenta.ReembolsosAPagar, "Reembolsos a pagar", TipoCuenta.Pasivo),
            (CodigosCuenta.TarjetasRegaloPorCanjear, "Tarjetas de regalo por canjear", TipoCuenta.Pasivo),
            (CodigosCuenta.Ventas, "Ventas", TipoCuenta.Ingreso),
            (CodigosCuenta.Envios, "Envíos", TipoCuenta.Ingreso),
            (CodigosCuenta.ComisionesMercadoPago, "Comisiones MercadoPago", TipoCuenta.Gasto),
            (CodigosCuenta.DiferenciasDeConciliacion, "Diferencias de conciliación", TipoCuenta.Gasto),
            (CodigosCuenta.TarjetasRegaloCortesia, "Tarjetas de regalo de cortesía", TipoCuenta.Gasto)
        };

        public static void SeedPlanDeCuentas(TesoreriaContext context)
        {
            var existentes = context.Cuentas
                .Select(c => c.Codigo)
                .ToHashSet(StringComparer.Ordinal);

            var nuevas = PlanDeCuentas
                .Where(c => !existentes.Contains(c.Codigo))
                .Select(c => new Cuenta
                {
                    Codigo = c.Codigo,
                    Nombre = c.Nombre,
                    Tipo = c.Tipo,
                    Activa = true
                })
                .ToList();

            if (nuevas.Count == 0) return;

            context.Cuentas.AddRange(nuevas);
            context.SaveChanges();
        }
    }
}
