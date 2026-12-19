using TiendaOnline.Application.Common;
using Xunit;

namespace TiendaOnline.Tests.Common
{
    /// <summary>
    /// Saneo compartido de la paginación: la página llega del query string y su
    /// producto por el tamaño no puede desbordar int (OFFSET negativo = 500 en SQL Server).
    /// </summary>
    public class PaginacionTests
    {
        [Theory]
        [InlineData(1, 10, 0)]
        [InlineData(2, 10, 10)]
        [InlineData(3, 25, 50)]
        public void CalcularSkip_PaginaNormal_DevuelveElOffset(int pagina, int tamano, int esperado)
        {
            Assert.Equal(esperado, Paginacion.CalcularSkip(pagina, tamano));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void CalcularSkip_PaginaNoPositiva_DevuelveCero(int pagina)
        {
            Assert.Equal(0, Paginacion.CalcularSkip(pagina, 10));
        }

        [Fact]
        public void CalcularSkip_TamanoNoPositivo_DevuelveCero()
        {
            Assert.Equal(0, Paginacion.CalcularSkip(5, 0));
        }

        [Fact]
        public void CalcularSkip_PaginaEnorme_NoDesbordaYSeAcotaAlMaximo()
        {
            // (int.MaxValue - 1) * 10 desborda int y el OFFSET negativo rompe SQL Server.
            Assert.Equal(int.MaxValue, Paginacion.CalcularSkip(int.MaxValue, 10));
        }

        [Fact]
        public void PagedResult_PaginaEnorme_NoDesbordaElDisplay()
        {
            var resultado = new PagedResult<int>(new[] { 1 }, total: 1, pagina: int.MaxValue, cantidad: 10);

            Assert.Equal(int.MaxValue, resultado.DesdeRegistro);
            Assert.Equal(1, resultado.HastaRegistro);
        }
    }
}
