namespace TiendaOnline.Application.Common
{
    public class PagedResult<T>
    {
        public IEnumerable<T> Items { get; set; }
        public int TotalRegistros { get; set; }
        public int PaginaActual { get; set; }
        public int RegistrosPorPagina { get; set; }
        public int TotalPaginas => RegistrosPorPagina <= 0
            ? 0
            : (int)Math.Ceiling(TotalRegistros / (double)RegistrosPorPagina);
        // El producto puede desbordar int con una página enorme (el dato llega del
        // query string): el cálculo en long mantiene el display sin wrap-around.
        public int DesdeRegistro => TotalRegistros == 0
            ? 0
            : (int)Math.Clamp((long)(PaginaActual - 1) * RegistrosPorPagina + 1, 1, int.MaxValue);
        public int HastaRegistro => (int)Math.Clamp((long)PaginaActual * RegistrosPorPagina, 0, TotalRegistros);

        // Constructor para facilitar la creación en el Service
        public PagedResult(IEnumerable<T> items, int total, int pagina, int cantidad)
        {
            Items = items;
            TotalRegistros = total;
            PaginaActual = pagina;
            RegistrosPorPagina = cantidad;
        }
    }
}
