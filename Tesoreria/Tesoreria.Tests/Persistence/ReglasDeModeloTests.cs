using Microsoft.EntityFrameworkCore;
using Tesoreria.Domain.Entities;
using Tesoreria.Tests.TestSupport;

namespace Tesoreria.Tests.Persistence
{
    /// <summary>
    /// Invariantes que la base hace cumplir y que el service no puede garantizar
    /// solo con un chequeo previo: la identidad del archivo y la unicidad de la
    /// referencia externa por origen (las filas sin referencia quedan afuera).
    /// </summary>
    public class ReglasDeModeloTests
    {
        [Fact]
        public void MovimientosExternos_ReferenciaUnicaPorOrigenYFiltradaPorNoNula()
        {
            using var db = new TestDatabase();
            using var context = db.CreateContext();

            var entidad = context.Model.FindEntityType(typeof(MovimientoExterno))!;
            var indice = Assert.Single(
                entidad.GetIndexes(),
                i => i.Properties.Select(p => p.Name).SequenceEqual(
                    new[]
                    {
                        nameof(MovimientoExterno.Origen),
                        nameof(MovimientoExterno.ReferenciaExterna)
                    }));

            Assert.True(indice.IsUnique);
            Assert.Equal("[ReferenciaExterna] IS NOT NULL", indice.GetFilter());
        }

        [Fact]
        public void TarjetasRegaloContabilizadas_EmisionYAnulacionUnicasPorIdentidadEconomica()
        {
            using var db = new TestDatabase();
            using var context = db.CreateContext();

            var entidad = context.Model.FindEntityType(typeof(TarjetaRegaloContabilizada))!;

            var porCompra = Assert.Single(
                entidad.GetIndexes(),
                i => i.Properties.Select(p => p.Name).SequenceEqual(
                    new[] { nameof(TarjetaRegaloContabilizada.Tipo), nameof(TarjetaRegaloContabilizada.CompraTarjetaRegaloId) }));

            Assert.True(porCompra.IsUnique);
            Assert.Equal("[CompraTarjetaRegaloId] IS NOT NULL", porCompra.GetFilter());

            var porTarjeta = Assert.Single(
                entidad.GetIndexes(),
                i => i.Properties.Select(p => p.Name).SequenceEqual(
                    new[] { nameof(TarjetaRegaloContabilizada.Tipo), nameof(TarjetaRegaloContabilizada.TarjetaRegaloId) }));

            Assert.True(porTarjeta.IsUnique);
            Assert.Equal("[TarjetaRegaloId] IS NOT NULL", porTarjeta.GetFilter());
        }

        [Fact]
        public void PagoRegistrado_MontoConTarjetaRegalo_ConPrecisionDeDinero()
        {
            using var db = new TestDatabase();
            using var context = db.CreateContext();

            var propiedad = context.Model.FindEntityType(typeof(PagoRegistrado))!
                .FindProperty(nameof(PagoRegistrado.MontoConTarjetaRegalo))!;

            Assert.Equal(18, propiedad.GetPrecision());
            Assert.Equal(2, propiedad.GetScale());
        }
    }
}
