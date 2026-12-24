using System.ComponentModel.DataAnnotations;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;

namespace TiendaOnline.Features.TarjetasRegalo
{
    public class TarjetasRegaloIndexViewModel : IValidatableObject
    {
        public List<MontoTarjetaRegaloDto> Montos { get; set; } = new();

        public bool Autenticado { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Elegí un monto del catálogo.")]
        [Display(Name = "Monto de cada tarjeta")]
        public int MontoTarjetaRegaloId { get; set; }

        [Range(1, 10, ErrorMessage = "Podés comprar entre 1 y 10 tarjetas.")]
        public int Cantidad { get; set; } = 1;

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

        [Display(Name = "Método de pago")]
        public MetodoPago MetodoPagoId { get; set; } = MetodoPago.MercadoPago;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (MetodoPagoId is not (MetodoPago.MercadoPago or MetodoPago.Transferencia))
            {
                yield return new ValidationResult(
                    "Seleccioná un método de pago.", new[] { nameof(MetodoPagoId) });
            }
        }
    }

    public class InstruccionesCompraTarjetaRegaloViewModel
    {
        public int CompraId { get; set; }
        public string NumeroCompra => CompraId.ToString("D6");
        public decimal Total { get; set; }
        public decimal MontoUnitario { get; set; }
        public int Cantidad { get; set; }
        public string Cbu { get; set; } = string.Empty;
        public string Alias { get; set; } = string.Empty;
        public string Titular { get; set; } = string.Empty;
        public string? ComprobanteUrl { get; set; }
        public bool PuedeSubirComprobante { get; set; }
        public bool Vencida { get; set; }
    }

    public class MisTarjetasRegaloViewModel
    {
        public List<TarjetaRegaloDto> Tarjetas { get; set; } = new();
        public List<CompraTarjetaRegaloDto> Compras { get; set; } = new();
    }

    public class PagoTarjetaRegaloViewModel
    {
        public bool Confirmada { get; set; }
        public string? Mensaje { get; set; }
    }
}
