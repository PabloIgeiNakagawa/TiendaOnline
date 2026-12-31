namespace TiendaOnline.Application.Reportes
{
    public class DashboardDto
    {
        public PeriodoReportes Periodo { get; set; } = PeriodoReportes.Todo;
        public MetricasGeneralesDto MetricasGenerales { get; set; } = new();
        public List<ProductoMasVendidoDto> TopProductos { get; set; } = new();
        public List<ClienteTopDto> TopClientes { get; set; } = new();
        public List<VentaPorCategoriaDto> VentasPorCategoria { get; set; } = new();
        public List<VentaPorMesDto> VentasPorMes { get; set; } = new();
        public EstadisticasPedidosDto EstadisticasPedidos { get; set; } = new();
        public List<VentaPorMetodoDePagoDto> VentasPorMetodoDePago { get; set; } = new();
        public List<VentasPorDiaHoraDto> VentasPorDiaHora { get; set; } = new();
        public List<StockInmovilizadoDto> StockInmovilizado { get; set; } = new();
    }

    public class MetricasGeneralesDto
    {
        public decimal VentasTotales { get; set; }
        public decimal VentasMesActual { get; set; }
        public int TotalPedidos { get; set; }
        public int PedidosMesActual { get; set; }
        public int TotalClientes { get; set; }
        public int ClientesMesActual { get; set; }
        public int ProductosBajoStock { get; set; }
        public decimal PromedioVentaPorPedido { get; set; }
        public double TiempoPromedioPreparacionHoras { get; set; }
        public decimal PorcentajeCambioVentas { get; set; }
        public decimal PorcentajeCambioPedidos { get; set; }
        public decimal PorcentajeCambioClientes { get; set; }
    }

    public class ProductoMasVendidoDto
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Categoria { get; set; } = string.Empty;
        public int CantidadVendida { get; set; }
        public decimal TotalVentas { get; set; }
        public string ImagenUrl { get; set; } = string.Empty;
    }

    public class ClienteTopDto
    {
        public int UsuarioId { get; set; }
        public string NombreCompleto { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public int TotalPedidos { get; set; }
        public decimal TotalGastado { get; set; }
        public DateTime UltimaCompra { get; set; }
    }

    public class VentaPorCategoriaDto
    {
        public string Categoria { get; set; } = string.Empty;
        public int CantidadProductos { get; set; }
        public decimal TotalVentas { get; set; }
        public int PorcentajeDelTotal { get; set; }
    }

    public class VentaPorMesDto
    {
        public int Mes { get; set; }
        public int Anio { get; set; }
        public string NombreMes { get; set; } = string.Empty;
        public decimal TotalVentas { get; set; }
        public int CantidadPedidos { get; set; }
    }

    public class EstadisticasPedidosDto
    {
        public int TotalNuevos { get; set; }
        public int TotalEnPreparacion { get; set; }
        public int TotalEnviados { get; set; }
        public int TotalEntregados { get; set; }
        public int TotalCancelados { get; set; }
        public decimal PorcentajeNuevos { get; set; }
        public decimal PorcentajeEnPreparacion { get; set; }
        public decimal PorcentajeEnviados { get; set; }
        public decimal PorcentajeEntregados { get; set; }
        public decimal PorcentajeCancelados { get; set; }
    }

    public class VentaPorMetodoDePagoDto
    {
        public string MetodoDePago { get; set; } = string.Empty;
        public int CantidadPedidos { get; set; }
        public decimal TotalVentas { get; set; }
        public int PorcentajeDelTotal { get; set; }
    }

    public class VentasPorDiaHoraDto
    {
        public string DiaSemana { get; set; } = string.Empty;
        public int OrdenDia { get; set; }
        public int Madrugada { get; set; }
        public int Manana { get; set; }
        public int Tarde { get; set; }
        public int Noche { get; set; }
    }

    public class StockInmovilizadoDto
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Categoria { get; set; } = string.Empty;
        public int Stock { get; set; }
        public decimal Precio { get; set; }
        public decimal ValorInvertido { get; set; }
        public DateTime? UltimaVenta { get; set; }

        // NULO = nunca vendido: el badge de la vista muestra "Nunca" en vez de
        // fingir que pasaron 90 días (el viejo default del campo).
        public int? DiasSinVenta { get; set; }
        public string ImagenUrl { get; set; } = string.Empty;
    }
}
