using System.ComponentModel.DataAnnotations;

namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Fuente externa que informa plata que entró. El origen decide contra qué
    /// método de pago se busca el match y qué cuenta recibe una diferencia.
    /// </summary>
    public enum OrigenMovimientoExterno
    {
        [Display(Name = "Liquidación MercadoPago")]
        LiquidacionMercadoPago = 0,

        [Display(Name = "Extracto bancario")]
        ExtractoBancario = 1,

        [Display(Name = "Arqueo de caja")]
        ArqueoCaja = 2
    }

    public enum EstadoMovimientoExterno
    {
        [Display(Name = "Pendiente")]
        Pendiente = 0,

        [Display(Name = "Conciliado")]
        Conciliado = 1,

        [Display(Name = "Con diferencia")]
        ConDiferencia = 2,

        /// <summary>Más de un pago candidato: lo decide una persona, no el algoritmo.</summary>
        Ambiguo = 3
    }

    /// <summary>
    /// Plata que entró según una fuente externa (liquidación de MercadoPago,
    /// extracto bancario o arqueo de caja) y su lazo con el pago registrado.
    /// Es la evidencia de la conciliación: no mueve el ledger. La diferencia y
    /// la cuenta sugerida alimentan el ajuste (maker-checker, fase posterior).
    /// </summary>
    public class MovimientoExterno
    {
        public int MovimientoExternoId { get; set; }

        public int? ImportacionConciliacionId { get; set; }
        public ImportacionConciliacion? Importacion { get; set; }

        public OrigenMovimientoExterno Origen { get; set; }

        public DateTime Fecha { get; set; }

        /// <summary>Importe que informó la fuente externa (el neto, en MercadoPago).</summary>
        public decimal Monto { get; set; }

        /// <summary>
        /// Referencia de la fuente (SOURCE_ID de MP, comprobante del banco).
        /// Es la llave de deduplicación de importaciones y el match fuerte.
        /// </summary>
        [MaxLength(100)]
        public string? ReferenciaExterna { get; set; }

        [MaxLength(200)]
        public string? Descripcion { get; set; }

        public EstadoMovimientoExterno Estado { get; set; } = EstadoMovimientoExterno.Pendiente;

        /// <summary>Pago conciliado: null en pendientes, ambiguos y arqueos.</summary>
        public int? PagoRegistradoId { get; set; }
        public PagoRegistrado? Pago { get; set; }

        /// <summary>
        /// Monto que el ledger esperaba: el pago en un match y el saldo de Caja
        /// en un arqueo. Se persiste para poder auditar la diferencia.
        /// </summary>
        public decimal? MontoEsperado { get; set; }

        /// <summary>Externo menos esperado: negativo = entró menos de lo esperado.</summary>
        public decimal? Diferencia { get; set; }

        /// <summary>Código de la cuenta que corresponde al ajuste sugerido.</summary>
        [MaxLength(20)]
        public string? CuentaSugerida { get; set; }
    }
}
