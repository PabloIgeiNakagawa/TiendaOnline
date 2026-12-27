using TiendaOnline.Domain.Entities;
using TiendaOnline.Extensions;

namespace TiendaOnline.Features.Home
{
    public class HomeAdminViewModel
    {
        // --- SECCIÓN: STATUS DEL SISTEMA ---
        public bool EstaDbOnline { get; set; }
        public string VersionApp { get; set; } = string.Empty;

        // --- SECCIÓN: RESUMEN DIARIO ---
        public ResumenDiarioViewModel ResumenDiario { get; set; } = new();

        // --- SECCIÓN: TIMELINE DE AUDITORÍA ---
        public List<AuditoriaItemViewModel> UltimosCambios { get; set; } = new();

        // --- SECCIÓN: ALERTAS DE PEDIDOS ---
        public int PaginaActual { get; set; } = 1;
        public int TotalPaginas { get; set; }
        public int TotalRegistros { get; set; }
        public List<PedidoEstancadoViewModel> PedidosEstancados { get; set; } = new();

        // --- SECCIÓN: MOVIMIENTOS DE STOCK ---
        public List<MovimientoStockItemViewModel> UltimosMovimientosStock { get; set; } = new();

        // --- SECCIÓN: PRODUCTOS BAJO STOCK ---
        public List<ProductoBajoStockItemViewModel> ProductosBajoStock { get; set; } = new();

        // --- SECCIÓN: PEDIDOS RECIENTES ---
        public List<PedidoRecienteItemViewModel> PedidosRecientes { get; set; } = new();
    }

    public class ResumenDiarioViewModel
    {
        public decimal VentasHoy { get; set; }
        public double PorcentajeVentas { get; set; }

        public int PedidosHoy { get; set; }
        public double PorcentajePedidos { get; set; }

        public int EnviadosHoy { get; set; }
        public double PorcentajeEnviados { get; set; }

        public int StockBajo { get; set; }

        public string FormatoMoneda(decimal valor) => "$" + valor.ToString("N0");
        public string FormatoPorcentaje(double valor) => valor >= 0 ? $"+{valor:F1}%" : $"{valor:F1}%";
        public string ClasePorcentaje(double valor) => valor >= 0 ? "text-success" : "text-danger";
    }

    public class AuditoriaItemViewModel
    {
        public string Usuario { get; set; } = string.Empty;
        public string Accion { get; set; } = string.Empty;
        public DateTime Fecha { get; set; }

        public string FechaRelativa => CalcularFechaRelativa(Fecha);

        private static string CalcularFechaRelativa(DateTime fecha)
        {
            var ts = new TimeSpan(DateTime.Now.Ticks - fecha.Ticks);
            double delta = Math.Abs(ts.TotalSeconds);

            if (delta < 60) return "ahora mismo";
            if (delta < 3600) return $"hace {ts.Minutes}m";
            if (delta < 86400) return $"hace {ts.Hours}h";
            return fecha.ToString("dd/MM HH:mm");
        }
    }

    public class PedidoEstancadoViewModel
    {
        public int PedidoId { get; set; }
        public string Cliente { get; set; } = string.Empty;
        public DateTime Fecha { get; set; }
        public double HorasTranscurridas { get; set; }

        public string ClaseColor => HorasTranscurridas > 72 ? "danger" : "warning";
    }

    public class MovimientoStockItemViewModel
    {
        public string ProductoNombre { get; set; } = string.Empty;
        public string ImagenUrl { get; set; } = string.Empty;
        public int Cantidad { get; set; }
        public int TipoMovimientoId { get; set; }
        public TipoMovimiento TipoMovimiento => (TipoMovimiento)TipoMovimientoId;
        public DateTime Fecha { get; set; }
        public string Observaciones { get; set; } = string.Empty;

        public string FechaRelativa => CalcularFechaRelativa(Fecha);

        private static string CalcularFechaRelativa(DateTime fecha)
        {
            var ts = new TimeSpan(DateTime.Now.Ticks - fecha.Ticks);
            double delta = Math.Abs(ts.TotalSeconds);

            if (delta < 60) return "ahora mismo";
            if (delta < 3600) return $"hace {ts.Minutes}m";
            if (delta < 86400) return $"hace {ts.Hours}h";
            return fecha.ToString("dd/MM HH:mm");
        }
    }

    public class ProductoBajoStockItemViewModel
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string ImagenUrl { get; set; } = string.Empty;
        public string Categoria { get; set; } = string.Empty;
        public int Stock { get; set; }

        public string BadgeClase => Stock <= 3 ? "text-bg-danger" : "text-bg-warning";
        public string BadgeTexto => Stock == 0 ? "Agotado" : $"{Stock} unidades";
    }

    public class PedidoRecienteItemViewModel
    {
        public int PedidoId { get; set; }
        public DateTime FechaPedido { get; set; }
        public string Cliente { get; set; } = string.Empty;
        public decimal Total { get; set; }
        public string EstadoPedido { get; set; } = string.Empty;
        public int EstadoPedidoId { get; set; }

        public string EstadoBadge => EstadoPedido switch
        {
            "Nuevo" => "text-bg-secondary",
            "EnPreparacion" => "text-bg-info",
            "Enviado" => "text-bg-primary",
            "Entregado" => "text-bg-success",
            "Cancelado" => "text-bg-danger",
            _ => "text-bg-secondary"
        };
    }
}
