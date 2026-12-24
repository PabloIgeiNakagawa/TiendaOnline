using System.ComponentModel.DataAnnotations;

namespace Tesoreria.Domain.Entities
{
    public enum EstadoPagoRegistrado
    {
        [Display(Name = "Aprobado")]
        Aprobado = 0,

        [Display(Name = "Reembolsado")]
        Reembolsado = 1
    }

    /// <summary>
    /// Proyección de los pagos de la tienda que Tesorería necesita para
    /// conciliar y para revertir un reembolso con el mismo desglose del cobro
    /// (subtotal, envío y método). No es la fuente de verdad del pedido: solo
    /// el reflejo de los eventos recibidos.
    /// </summary>
    public class PagoRegistrado
    {
        public int PagoRegistradoId { get; set; }

        /// <summary>Evento que trajo el pago: idempotencia de la proyección.</summary>
        public Guid EventoId { get; set; }

        public int PedidoId { get; set; }

        [Required]
        [MaxLength(30)]
        public string MetodoPago { get; set; } = string.Empty;

        public decimal Monto { get; set; }

        public decimal Subtotal { get; set; }

        public decimal CostoEnvio { get; set; }

        /// <summary>Parte del total cubierta al canjear una tarjeta de regalo.</summary>
        public decimal MontoConTarjetaRegalo { get; set; }

        public DateTime Fecha { get; set; }

        [MaxLength(100)]
        public string? TransaccionPagoId { get; set; }

        public EstadoPagoRegistrado Estado { get; set; } = EstadoPagoRegistrado.Aprobado;

        public int AsientoId { get; set; }
        public Asiento Asiento { get; set; } = null!;

        public int? AsientoReembolsoId { get; set; }
        public Asiento? AsientoReembolso { get; set; }
    }
}
