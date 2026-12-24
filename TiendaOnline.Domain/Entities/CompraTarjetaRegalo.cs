using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    public enum EstadoCompraTarjetaRegalo
    {
        [Display(Name = "Pendiente de pago")]
        Pendiente = 0,

        [Display(Name = "Pagada")]
        Pagada = 1,

        [Display(Name = "Rechazada")]
        Rechazada = 2,

        [Display(Name = "Vencida")]
        Vencida = 3
    }

    /// <summary>
    /// Compra de tarjetas de regalo: no es un pedido de catálogo (no lleva stock
    /// ni productos). Al confirmarse el pago se emiten <see cref="Cantidad"/>
    /// tarjetas con códigos distintos y se avisa por email al destinatario.
    /// </summary>
    public class CompraTarjetaRegalo
    {
        public const int MaximoTarjetasPorCompra = 10;
        public static readonly TimeSpan TiempoMaximoPagoPendiente = TimeSpan.FromHours(24);

        [Key]
        public int CompraTarjetaRegaloId { get; set; }

        [Required]
        public int UsuarioId { get; set; }
        public Usuario Usuario { get; set; } = null!;

        [Range(1, double.MaxValue)]
        public decimal MontoUnitario { get; set; }

        [Range(1, MaximoTarjetasPorCompra)]
        public int Cantidad { get; set; } = 1;

        public decimal Total { get; set; }

        [Required]
        public MetodoPago MetodoPago { get; set; } = MetodoPago.MercadoPago;

        [Required]
        public EstadoCompraTarjetaRegalo Estado { get; set; } = EstadoCompraTarjetaRegalo.Pendiente;

        [Required]
        [MaxLength(100)]
        public string DestinatarioNombre { get; set; } = string.Empty;

        [Required]
        [MaxLength(150)]
        public string DestinatarioEmail { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Mensaje { get; set; }

        [Required]
        public DateTime FechaCompra { get; set; } = DateTime.Now;

        public DateTime? FechaPago { get; set; }

        [MaxLength(100)]
        public string? TransaccionPagoId { get; set; }

        [MaxLength(500)]
        public string? ComprobanteUrl { get; set; }

        public DateTime? FechaComprobante { get; set; }

        public ICollection<TarjetaRegalo> Tarjetas { get; set; } = new List<TarjetaRegalo>();

        public bool EstaVencida() =>
            Estado == EstadoCompraTarjetaRegalo.Pendiente
            && FechaCompra.Add(TiempoMaximoPagoPendiente) <= DateTime.Now;
    }
}
