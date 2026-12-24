using System.ComponentModel.DataAnnotations;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;

namespace TiendaOnline.Features.TarjetasRegalo.Admin
{
    public class AdminTarjetasRegaloListadoViewModel
    {
        public List<TarjetaRegaloDto> Tarjetas { get; set; } = new();
        public EstadoTarjetaRegalo? Estado { get; set; }
        public string? Email { get; set; }
        public string? Codigo { get; set; }
    }

    public class AdminTarjetaRegaloDetalleViewModel
    {
        public TarjetaRegaloDto Tarjeta { get; set; } = null!;
        public List<MovimientoTarjetaRegaloDto> Movimientos { get; set; } = new();
        public CompraTarjetaRegaloDto? Compra { get; set; }
        public bool PuedeAnular { get; set; }
    }

    public class AdminEmitirTarjetaRegaloViewModel
    {
        [Required(ErrorMessage = "Ingresá el monto de la tarjeta.")]
        [Range(typeof(decimal), "0.01", "999999999", ParseLimitsInInvariantCulture = true,
            ErrorMessage = "El monto debe ser mayor a cero.")]
        [Display(Name = "Monto")]
        public decimal Monto { get; set; }

        [Required(ErrorMessage = "El nombre del destinatario es obligatorio.")]
        [StringLength(100, ErrorMessage = "El nombre no puede superar los 100 caracteres.")]
        [Display(Name = "Nombre del destinatario")]
        public string DestinatarioNombre { get; set; } = string.Empty;

        [Required(ErrorMessage = "El email del destinatario es obligatorio.")]
        [EmailAddress(ErrorMessage = "Ingresá un email válido.")]
        [StringLength(150, ErrorMessage = "El email no puede superar los 150 caracteres.")]
        [Display(Name = "Email del destinatario")]
        public string DestinatarioEmail { get; set; } = string.Empty;

        [StringLength(500, ErrorMessage = "El mensaje no puede superar los 500 caracteres.")]
        [Display(Name = "Mensaje (opcional)")]
        public string? Mensaje { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Vencimiento (opcional)")]
        public DateTime? FechaVencimiento { get; set; }
    }

    public class AdminMontoTarjetaRegaloFormViewModel
    {
        public int MontoTarjetaRegaloId { get; set; }

        [Required(ErrorMessage = "Ingresá el monto.")]
        [Range(typeof(decimal), "0.01", "999999999", ParseLimitsInInvariantCulture = true,
            ErrorMessage = "El monto debe ser mayor a cero.")]
        [Display(Name = "Monto")]
        public decimal Monto { get; set; }

        [Range(0, 9999, ErrorMessage = "El orden debe ser un número entre 0 y 9999.")]
        [Display(Name = "Orden")]
        public int Orden { get; set; }

        [Display(Name = "Activo")]
        public bool Activo { get; set; } = true;
    }

    public class AdminMontosTarjetaRegaloViewModel
    {
        public List<MontoTarjetaRegaloDto> Montos { get; set; } = new();
    }

    public class AdminComprasTarjetaRegaloViewModel
    {
        public List<CompraTarjetaRegaloListadoDto> Compras { get; set; } = new();
        public EstadoCompraTarjetaRegalo? Estado { get; set; }
    }
}
