namespace TiendaOnline.Application.Reportes
{
    /// <summary>
    /// Presets de período del dashboard de reportes. La clave viaja por query
    /// string (?periodo=7d...) y se conserva en el export; sin valor o con una
    /// clave desconocida cae a Todo (comportamiento histórico del dashboard).
    /// </summary>
    public enum PeriodoReportes
    {
        UltimoDia,
        Ultimos3Dias,
        UltimaSemana,
        UltimoMes,
        Ultimos3Meses,
        Ultimos6Meses,
        Ultimos12Meses,
        Todo
    }

    public static class PeriodoReportesExtensions
    {
        public static IReadOnlyList<PeriodoReportes> Todos { get; } = new[]
        {
            PeriodoReportes.Todo,
            PeriodoReportes.UltimoDia,
            PeriodoReportes.Ultimos3Dias,
            PeriodoReportes.UltimaSemana,
            PeriodoReportes.UltimoMes,
            PeriodoReportes.Ultimos3Meses,
            PeriodoReportes.Ultimos6Meses,
            PeriodoReportes.Ultimos12Meses
        };

        public static string Clave(this PeriodoReportes periodo) => periodo switch
        {
            PeriodoReportes.UltimoDia => "1d",
            PeriodoReportes.Ultimos3Dias => "3d",
            PeriodoReportes.UltimaSemana => "7d",
            PeriodoReportes.UltimoMes => "30d",
            PeriodoReportes.Ultimos3Meses => "90d",
            PeriodoReportes.Ultimos6Meses => "180d",
            PeriodoReportes.Ultimos12Meses => "12m",
            _ => "todo"
        };

        public static string Etiqueta(this PeriodoReportes periodo) => periodo switch
        {
            PeriodoReportes.UltimoDia => "Último día",
            PeriodoReportes.Ultimos3Dias => "Últimos 3 días",
            PeriodoReportes.UltimaSemana => "Última semana",
            PeriodoReportes.UltimoMes => "Último mes",
            PeriodoReportes.Ultimos3Meses => "Últimos 3 meses",
            PeriodoReportes.Ultimos6Meses => "Últimos 6 meses",
            PeriodoReportes.Ultimos12Meses => "Últimos 12 meses",
            _ => "Todo"
        };

        public static string TituloEvolucion(this PeriodoReportes periodo) => periodo switch
        {
            PeriodoReportes.UltimoDia => "Ventas del último día",
            PeriodoReportes.Ultimos3Dias => "Ventas de los últimos 3 días",
            PeriodoReportes.UltimaSemana => "Ventas de la última semana",
            PeriodoReportes.UltimoMes => "Ventas del último mes",
            PeriodoReportes.Ultimos3Meses => "Ventas de los últimos 3 meses",
            PeriodoReportes.Ultimos6Meses => "Ventas de los últimos 6 meses",
            _ => "Ventas de los últimos 12 meses"
        };

        // Labels de las métricas: en Todo el dashboard conserva las tarjetas
        // "del mes" de siempre; en un período filtrado hablan del período.
        public static string EtiquetaVentas(this PeriodoReportes periodo)
            => periodo == PeriodoReportes.Todo ? "Ventas del mes" : "Ventas del período";

        public static string EtiquetaPedidos(this PeriodoReportes periodo)
            => periodo == PeriodoReportes.Todo ? "Pedidos del mes" : "Pedidos del período";

        public static string LeyendaComparacion(this PeriodoReportes periodo)
            => periodo == PeriodoReportes.Todo ? "vs mes anterior" : "vs período anterior";

        public static PeriodoReportes Parsear(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
            {
                return PeriodoReportes.Todo;
            }

            return valor.Trim().ToLowerInvariant() switch
            {
                "1d" => PeriodoReportes.UltimoDia,
                "3d" => PeriodoReportes.Ultimos3Dias,
                "7d" => PeriodoReportes.UltimaSemana,
                "30d" => PeriodoReportes.UltimoMes,
                "90d" => PeriodoReportes.Ultimos3Meses,
                "180d" => PeriodoReportes.Ultimos6Meses,
                "12m" => PeriodoReportes.Ultimos12Meses,
                _ => PeriodoReportes.Todo
            };
        }
    }
}
