namespace TiendaOnline.Application.Common
{
    /// <summary>
    /// Saneo compartido de la paginación que llega del query string.
    /// </summary>
    public static class Paginacion
    {
        /// <summary>
        /// Offset para el Skip sin desbordar int: (pagina - 1) * tamano con una
        /// página enorme (p. ej. int.MaxValue) desborda y el OFFSET negativo
        /// rompe SQL Server. El producto se calcula en long y se acota al
        /// máximo que acepta Skip.
        /// </summary>
        public static int CalcularSkip(int pagina, int tamanoPagina)
        {
            if (pagina <= 1 || tamanoPagina <= 0)
                return 0;

            var skip = (long)(pagina - 1) * tamanoPagina;
            return skip > int.MaxValue ? int.MaxValue : (int)skip;
        }
    }
}
