using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Features.Envios.Admin
{
    /// <summary>Fila editable del panel de envíos: costo por provincia y toggle de zonas.</summary>
    public class ZonaEnvioFormularioViewModel
    {
        public int ZonaEnvioId { get; set; }

        public string Provincia { get; set; } = string.Empty;

        public bool Activa { get; set; }

        [Range(0, 1_000_000, ErrorMessage = "El costo no puede ser negativo.")]
        [Display(Name = "Costo de envío")]
        public decimal Costo { get; set; }
    }

    /// <summary>
    /// Costo que llega del POST de una zona. Viaja como texto porque el input
    /// type="number" manda punto decimal (formato invariant) y con la cultura
    /// global es-AR el binder de decimal leería "500.00" como 50000.
    /// </summary>
    public class EditarZonaEnvioFormularioViewModel
    {
        public int ZonaEnvioId { get; set; }

        public string Provincia { get; set; } = string.Empty;

        public bool Activa { get; set; }

        public string? Costo { get; set; }
    }

    /// <summary>Formulario del umbral de envío gratis por subtotal (0 = deshabilitado).</summary>
    public class EnvioGratisFormularioViewModel
    {
        public string? EnvioGratisDesde { get; set; }
    }

    /// <summary>Listado del panel de envíos: una tarifa por provincia y el umbral de envío gratis.</summary>
    public class EnvioListadoViewModel
    {
        public List<ZonaEnvioFormularioViewModel> Zonas { get; set; } = new();
        public decimal EnvioGratisDesde { get; set; }
    }
}
