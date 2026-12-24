namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Códigos del plan de cuentas. Son el contrato entre la semilla, la
    /// contabilización de eventos y las consultas: un literal con typo dejaría
    /// la cuenta sin resolver.
    /// </summary>
    public static class CodigosCuenta
    {
        public const string Caja = "1.1";
        public const string Banco = "1.2";
        public const string MercadoPagoACobrar = "1.3";
        public const string ReembolsosAPagar = "2.1";
        public const string TarjetasRegaloPorCanjear = "2.2";
        public const string Ventas = "4.1";
        public const string Envios = "4.2";
        public const string ComisionesMercadoPago = "5.1";
        public const string DiferenciasDeConciliacion = "5.2";
        public const string TarjetasRegaloCortesia = "5.3";
    }
}
