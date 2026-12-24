using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    public enum EstadoTarjetaRegalo
    {
        [Display(Name = "Activa")]
        Activa = 0,

        [Display(Name = "Agotada")]
        Agotada = 1,

        [Display(Name = "Anulada")]
        Anulada = 2,

        [Display(Name = "Vencida")]
        Vencida = 3
    }

    public enum OrigenTarjetaRegalo
    {
        [Display(Name = "Compra online")]
        Compra = 0,

        [Display(Name = "Emisión manual")]
        Manual = 1
    }

    /// <summary>
    /// Tarjeta de regalo: pasivo de la tienda. El dinero entra al emitirse y se
    /// reconoce como venta recién al canjearse en un pedido. El código es la
    /// llave pública (CSPRNG, no enumerable) y el saldo se mueve solo con
    /// movimientos auditables.
    /// </summary>
    public class TarjetaRegalo
    {
        [Key]
        public int TarjetaRegaloId { get; set; }

        [Required]
        [MaxLength(19)]
        public string Codigo { get; set; } = string.Empty;

        [Range(0, double.MaxValue)]
        public decimal MontoInicial { get; set; }

        [Range(0, double.MaxValue)]
        public decimal Saldo { get; set; }

        [Required]
        public EstadoTarjetaRegalo Estado { get; set; } = EstadoTarjetaRegalo.Activa;

        [Required]
        public DateTime FechaEmision { get; set; } = DateTime.Now;

        /// <summary>Null = sin vencimiento (configurable por AppSettings).</summary>
        public DateTime? FechaVencimiento { get; set; }

        [Required]
        public OrigenTarjetaRegalo Origen { get; set; } = OrigenTarjetaRegalo.Compra;

        /// <summary>Quién la compró. Null en la emisión manual de cortesía.</summary>
        public int? CompradorUsuarioId { get; set; }
        public Usuario? CompradorUsuario { get; set; }

        [Required]
        [MaxLength(100)]
        public string DestinatarioNombre { get; set; } = string.Empty;

        [Required]
        [MaxLength(150)]
        public string DestinatarioEmail { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Mensaje { get; set; }

        public int? CompraTarjetaRegaloId { get; set; }
        public CompraTarjetaRegalo? Compra { get; set; }

        public ICollection<MovimientoTarjetaRegalo> Movimientos { get; set; } = new List<MovimientoTarjetaRegalo>();

        /// <summary>Una tarjeta vencida ya no se puede canjear aunque conserve saldo.</summary>
        public bool EstaVigente(DateTime ahora) =>
            Estado == EstadoTarjetaRegalo.Activa
            && Saldo > 0
            && (FechaVencimiento == null || FechaVencimiento >= ahora);
    }
}
