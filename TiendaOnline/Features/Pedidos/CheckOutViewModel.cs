using System.ComponentModel.DataAnnotations;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Enums;

namespace TiendaOnline.Features.Pedidos
{
    public class CheckOutViewModel
    {
        // Resumen del Carrito
        public List<CheckOutItemViewModel> Items { get; set; } = new();
        public decimal SubTotal { get; set; }
        public decimal CostoEnvio { get; set; }
        public decimal Total => SubTotal + CostoEnvio;

        // Umbral de subtotal para envío gratis a domicilio (0 = deshabilitado). Solo
        // display para el aviso en vivo: el descuento real lo recalcula el server al
        // crear el pedido con el carrito validado.
        public decimal EnvioGratisDesde { get; set; }

        // Lógica de Entrega
        // El guard server-side real es la exigencia de dirección cuando la entrega
        // es envío a domicilio (FinalizarCompra); [Required] sobre un enum no
        // valida nada en el binding (default 0 = RetiroLocal).
        public MetodoEntrega MetodoEntrega { get; set; }

        // Direcciones
        // Para mostrar un Dropdown con las direcciones que el usuario ya guardó antes
        public List<DireccionGuardadaViewModel> DireccionesGuardadas { get; set; } = new();
        public int? DireccionSeleccionadaId { get; set; } // Si elige una existente

        // Si decide cargar una nueva, usamos tu ViewModel actual
        public CheckOutDatosViewModel NuevaDireccion { get; set; } = new();

        // Método de pago (era del paso de Confirmación: el wizard funde ambos pasos
        // en un solo POST). El guard server-side exige MercadoPago o Transferencia:
        // el default del enum (0) no es un método válido.
        public MetodoPago MetodoPagoId { get; set; }

        // Canje de tarjeta de regalo (opcional, una por pedido). El monto lo
        // calcula el server contra el total real al crear el pedido; acá solo
        // viaja el código que tipeó el cliente.
        public string? CodigoTarjetaRegalo { get; set; }
    }

    public class DireccionGuardadaViewModel
    {
        public int DireccionId { get; set; }
        public string Etiqueta { get; set; } = string.Empty; // Ej: "Casa", "Trabajo"
        public string Calle { get; set; } = string.Empty;
        public string Numero { get; set; } = string.Empty;
        public string? Piso { get; set; }
        public string? Departamento { get; set; }
        public string Localidad { get; set; } = string.Empty;
        public string Provincia { get; set; } = string.Empty;
        public string CodigoPostal { get; set; } = string.Empty;
        public string? Observaciones { get; set; }
    }

    public class CheckOutItemViewModel
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public decimal Precio { get; set; } // precio efectivo
        public decimal PrecioLista { get; set; } // precio de lista para tachar en la UI; 0 = sin dato (ej. sesión guardada antes de este dato)
        public int Cantidad { get; set; }
        public string? ImagenUrl { get; set; }
    }

    public class CheckOutDatosViewModel
    {
        [Required(ErrorMessage = "La etiqueta es obligatoria (Ej: Mi Casa, Trabajo).")]
        [StringLength(50, ErrorMessage = "La etiqueta no puede superar los 50 caracteres.")]
        [Display(Name = "Etiqueta")]
        public string Etiqueta { get; set; } = string.Empty;

        [Required(ErrorMessage = "La provincia es obligatoria.")]
        [StringLength(50)]
        public string Provincia { get; set; } = string.Empty;

        [Required(ErrorMessage = "La localidad es obligatoria.")]
        [StringLength(100)]
        public string Localidad { get; set; } = string.Empty;

        [Required(ErrorMessage = "El código postal es obligatorio.")]
        [DataType(DataType.PostalCode)]
        [StringLength(10, MinimumLength = 4, ErrorMessage = "El código postal debe tener entre 4 y 10 caracteres.")]
        [Display(Name = "Código Postal")]
        public string CodigoPostal { get; set; } = string.Empty;

        [Required(ErrorMessage = "El nombre de la calle es obligatorio.")]
        [StringLength(100)]
        public string Calle { get; set; } = string.Empty;

        [Required(ErrorMessage = "El número es obligatorio.")]
        [RegularExpression(@"^[0-9]+$", ErrorMessage = "El número debe contener solo dígitos.")]
        [StringLength(10)]
        public string Numero { get; set; } = string.Empty;

        [StringLength(10)]
        [Display(Name = "Piso (Opcional)")]
        public string? Piso { get; set; }

        [StringLength(10)]
        [Display(Name = "Depto (Opcional)")]
        public string? Departamento { get; set; }

        [StringLength(100)]
        [Display(Name = "Observaciones de entrega (Opcional)")]
        public string? Observaciones { get; set; }
    }
}
