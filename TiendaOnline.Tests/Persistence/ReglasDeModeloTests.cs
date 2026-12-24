using Microsoft.EntityFrameworkCore;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Persistence
{
    /// <summary>
    /// Guardas sobre el modelo de datos: la shape de la FK Producto→Categoría es una
    /// regla de negocio (bajar una categoría no puede arrastrar productos) y la
    /// convención de EF la dejaba en Cascade. El test fija la decisión contra
    /// regresiones: si alguien saca la config explícita, queda Cascade y el test avisa.
    /// </summary>
    public class ReglasDeModeloTests
    {
        private readonly TestDatabase _db = new();

        [Fact]
        public void Producto_Categoria_FKEsObligatoriaYRestrictAlBorrar()
        {
            using var context = _db.CreateContext();

            var producto = context.Model.FindEntityType(typeof(Producto))!;
            var fk = Assert.Single(producto.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(Categoria));

            // Obligatoria: todo producto pertenece a una categoría.
            Assert.True(fk.IsRequired);

            // Restrict: la base rechaza borrar una categoría con productos (la baja
            // comercial de categorías es lógica; el borrado físico solo aplica a filas sin hijos).
            Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
        }

        [Fact]
        public void Caracteristicas_CascadasYFKObligatorias()
        {
            using var context = _db.CreateContext();

            // Campo definido por la categoría: muere con ella (hijo de configuración).
            var campo = context.Model.FindEntityType(typeof(CaracteristicaCategoria))!;
            var fkCategoria = Assert.Single(campo.GetForeignKeys());
            Assert.True(fkCategoria.IsRequired);
            Assert.Equal(DeleteBehavior.Cascade, fkCategoria.DeleteBehavior);

            // Valor cargado en un producto: muere con el producto o con el campo;
            // el nombre del campo nunca se copia en la fila del valor.
            var valor = context.Model.FindEntityType(typeof(CaracteristicaProducto))!;
            Assert.Equal(2, valor.GetForeignKeys().Count());
            Assert.All(valor.GetForeignKeys(), fk =>
            {
                Assert.True(fk.IsRequired);
                Assert.Equal(DeleteBehavior.Cascade, fk.DeleteBehavior);
            });
        }

        [Fact]
        public void Caracteristicas_IndicesUnicosPorCategoriaYPorProducto()
        {
            using var context = _db.CreateContext();

            // Un nombre de campo por categoría (match case-insensitive en SQL
            // Server; el guard del service mantiene la regla en SQLite).
            var campo = context.Model.FindEntityType(typeof(CaracteristicaCategoria))!;
            var indiceCampo = Assert.Single(campo.GetIndexes(),
                i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "CategoriaId", "Nombre" }));
            Assert.True(indiceCampo.IsUnique);

            // Una fila por (producto, campo): la ficha se arma por join y no
            // admite valores duplicados del mismo campo.
            var valor = context.Model.FindEntityType(typeof(CaracteristicaProducto))!;
            var indiceValor = Assert.Single(valor.GetIndexes(),
                i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "ProductoId", "CaracteristicaCategoriaId" }));
            Assert.True(indiceValor.IsUnique);
        }

        [Fact]
        public void Favoritos_FKCascadeConIndiceUnicoPorUsuarioYProducto()
        {
            using var context = _db.CreateContext();

            // El favorito es hijo del usuario y del producto: se va con cualquiera
            // de los dos (baja de cuenta o del producto sin filas huérfanas).
            var favorito = context.Model.FindEntityType(typeof(FavoritoUsuario))!;
            Assert.Equal("FavoritosUsuarios", favorito.GetTableName());
            Assert.Equal(2, favorito.GetForeignKeys().Count());
            Assert.All(favorito.GetForeignKeys(), fk =>
            {
                Assert.True(fk.IsRequired);
                Assert.Equal(DeleteBehavior.Cascade, fk.DeleteBehavior);
            });

            // Una fila por (usuario, producto): dos pestañas toggleando a la vez
            // no pueden duplicar el corazón.
            var indice = Assert.Single(favorito.GetIndexes(), i => i.IsUnique);
            Assert.Equal(new[] { nameof(FavoritoUsuario.UsuarioId), nameof(FavoritoUsuario.ProductoId) },
                indice.Properties.Select(p => p.Name));
        }

        [Fact]
        public void CodigosRecuperacion_FKCascadeConUsuario()
        {
            using var context = _db.CreateContext();

            // Los códigos son material de seguridad del usuario: se van con él.
            var codigo = context.Model.FindEntityType(typeof(CodigoRecuperacion))!;
            var fk = Assert.Single(codigo.GetForeignKeys());
            Assert.Equal(typeof(Usuario), fk.PrincipalEntityType.ClrType);
            Assert.True(fk.IsRequired);
            Assert.Equal(DeleteBehavior.Cascade, fk.DeleteBehavior);
            Assert.Equal("CodigosRecuperacion", codigo.GetTableName());
        }

        [Fact]
        public void EventosOutbox_EventoIdUnicoYColaIndexadaPorPublicadoEn()
        {
            using var context = _db.CreateContext();

            // El EventoId es la clave idempotente del consumidor: no puede repetirse.
            var outbox = context.Model.FindEntityType(typeof(EventoOutbox))!;
            Assert.Equal("EventosOutbox", outbox.GetTableName());

            var unico = Assert.Single(outbox.GetIndexes(), i => i.IsUnique);
            Assert.Equal(new[] { nameof(EventoOutbox.EventoId) },
                unico.Properties.Select(p => p.Name));

            // El barrido del publicador filtra por PublicadoEn IS NULL.
            Assert.Contains(outbox.GetIndexes(),
                i => !i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(EventoOutbox.PublicadoEn) }));
        }

        [Fact]
        public void EstadosDelNegocio_GuardadosComoTexto()
        {
            // Regla única desde EstadosEnTexto: los estados del negocio se guardan
            // como texto ('EnPreparacion', no 1) — la base es legible para quien la
            // mira directamente. EF traduce en ambos sentidos, el código no cambia.
            // Si alguien saca una de las conversiones, el test avisa.
            using var context = _db.CreateContext();

            var pedido = context.Model.FindEntityType(typeof(Pedido))!;
            AssertConversionATexto(pedido.FindProperty(nameof(Pedido.Estado))!);
            AssertConversionATexto(pedido.FindProperty(nameof(Pedido.EstadoPago))!);
            AssertConversionATexto(pedido.FindProperty(nameof(Pedido.MetodoPago))!);

            var usuario = context.Model.FindEntityType(typeof(Usuario))!;
            AssertConversionATexto(usuario.FindProperty(nameof(Usuario.Rol))!);

            var movimiento = context.Model.FindEntityType(typeof(MovimientoStock))!;
            AssertConversionATexto(movimiento.FindProperty(nameof(MovimientoStock.Tipo))!);
        }

        [Fact]
        public void TarjetasRegalo_CodigoUnicoEstadosTextoYPrecisiones()
        {
            using var context = _db.CreateContext();

            // El código es la llave pública de la tarjeta: no puede repetirse y
            // mide 17 caracteres (TS-XXXX-XXXX-XXXX) con tope declarado de 19.
            var tarjeta = context.Model.FindEntityType(typeof(TarjetaRegalo))!;
            Assert.Equal("TarjetasRegalo", tarjeta.GetTableName());
            Assert.Equal(19, tarjeta.FindProperty(nameof(TarjetaRegalo.Codigo))!.GetMaxLength());

            var unico = Assert.Single(tarjeta.GetIndexes(), i => i.IsUnique);
            Assert.Equal(new[] { nameof(TarjetaRegalo.Codigo) }, unico.Properties.Select(p => p.Name));

            // Estados y origen legibles en la base (misma regla que Pedido).
            AssertConversionATexto(tarjeta.FindProperty(nameof(TarjetaRegalo.Estado))!);
            AssertConversionATexto(tarjeta.FindProperty(nameof(TarjetaRegalo.Origen))!);

            // Dinero con dos decimales.
            Assert.Equal(18, tarjeta.FindProperty(nameof(TarjetaRegalo.MontoInicial))!.GetPrecision());
            Assert.Equal(18, tarjeta.FindProperty(nameof(TarjetaRegalo.Saldo))!.GetPrecision());

            // El comprador y la compra son historia: borrar cualquiera de los dos
            // no puede arrastrar la tarjeta emitida (Restrict en ambas FKs).
            Assert.Equal(2, tarjeta.GetForeignKeys().Count());
            Assert.All(tarjeta.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
            Assert.All(tarjeta.GetForeignKeys(), fk => Assert.False(fk.IsRequired));
        }

        [Fact]
        public void MontosTarjetaRegalo_MontoUnicoYPrecision()
        {
            using var context = _db.CreateContext();

            // Catálogo de denominaciones: el admin no puede cargar el mismo monto
            // dos veces (el select del checkout se duplicaría).
            var monto = context.Model.FindEntityType(typeof(MontoTarjetaRegalo))!;
            Assert.Equal("MontosTarjetaRegalo", monto.GetTableName());
            Assert.Equal(18, monto.FindProperty(nameof(MontoTarjetaRegalo.Monto))!.GetPrecision());

            var unico = Assert.Single(monto.GetIndexes(), i => i.IsUnique);
            Assert.Equal(new[] { nameof(MontoTarjetaRegalo.Monto) }, unico.Properties.Select(p => p.Name));
        }

        [Fact]
        public void ComprasTarjetaRegalo_EstadosTextoYFKRrestrict()
        {
            using var context = _db.CreateContext();

            var compra = context.Model.FindEntityType(typeof(CompraTarjetaRegalo))!;
            Assert.Equal("ComprasTarjetaRegalo", compra.GetTableName());

            // Estado de la compra y método de pago como texto.
            AssertConversionATexto(compra.FindProperty(nameof(CompraTarjetaRegalo.Estado))!);
            AssertConversionATexto(compra.FindProperty(nameof(CompraTarjetaRegalo.MetodoPago))!);

            Assert.Equal(18, compra.FindProperty(nameof(CompraTarjetaRegalo.MontoUnitario))!.GetPrecision());
            Assert.Equal(18, compra.FindProperty(nameof(CompraTarjetaRegalo.Total))!.GetPrecision());

            // La compra pertenece al usuario que la pagó: borrar la cuenta no
            // puede llevarse el registro de dinero (Restrict).
            var fk = Assert.Single(compra.GetForeignKeys());
            Assert.Equal(typeof(Usuario), fk.PrincipalEntityType.ClrType);
            Assert.True(fk.IsRequired);
            Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
        }

        [Fact]
        public void MovimientosTarjetaRegalo_FKRrestrictYSetNullDelPedido()
        {
            using var context = _db.CreateContext();

            var movimiento = context.Model.FindEntityType(typeof(MovimientoTarjetaRegalo))!;
            Assert.Equal("MovimientosTarjetaRegalo", movimiento.GetTableName());
            AssertConversionATexto(movimiento.FindProperty(nameof(MovimientoTarjetaRegalo.Tipo))!);
            Assert.Equal(18, movimiento.FindProperty(nameof(MovimientoTarjetaRegalo.Monto))!.GetPrecision());
            Assert.Equal(18, movimiento.FindProperty(nameof(MovimientoTarjetaRegalo.SaldoResultante))!.GetPrecision());

            // El historial es evidencia del saldo: la tarjeta no se borra con él.
            var fkTarjeta = Assert.Single(movimiento.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(TarjetaRegalo));
            Assert.True(fkTarjeta.IsRequired);
            Assert.Equal(DeleteBehavior.Restrict, fkTarjeta.DeleteBehavior);

            // El pedido es contexto opcional (emisión manual no tiene pedido):
            // si el pedido desaparece, el movimiento queda huérfano pero vivo.
            var fkPedido = Assert.Single(movimiento.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(Pedido));
            Assert.False(fkPedido.IsRequired);
            Assert.Equal(DeleteBehavior.SetNull, fkPedido.DeleteBehavior);
        }

        [Fact]
        public void Pedido_TarjetaRegaloRestrictYPrecisionDelMontoAplicado()
        {
            using var context = _db.CreateContext();

            // El pedido recuerda la tarjeta aplicada: no puede borrarse mientras
            // la referencia exista (la reversión se apoya en ese snapshot).
            var pedido = context.Model.FindEntityType(typeof(Pedido))!;
            var fk = Assert.Single(pedido.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(TarjetaRegalo));
            Assert.False(fk.IsRequired);
            Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);

            Assert.Equal(18, pedido.FindProperty(nameof(Pedido.MontoConTarjetaRegalo))!.GetPrecision());
        }

        [Fact]
        public void Resenas_FKCascadeConUsuarioYProducto_SetNullPedido_UnicaPorUsuarioYProducto()
        {
            using var context = _db.CreateContext();

            var resena = context.Model.FindEntityType(typeof(ResenaProducto))!;
            Assert.Equal("ResenasProducto", resena.GetTableName());
            Assert.Equal(1000, resena.FindProperty(nameof(ResenaProducto.Comentario))!.GetMaxLength());

            // Hijo del usuario y del producto (como el favorito): se va con
            // cualquiera de los dos. El pedido que la habilitó es contexto
            // opcional: si desaparece, la reseña sigue viva.
            Assert.Equal(3, resena.GetForeignKeys().Count());

            var fkUsuario = Assert.Single(resena.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(Usuario));
            Assert.True(fkUsuario.IsRequired);
            Assert.Equal(DeleteBehavior.Cascade, fkUsuario.DeleteBehavior);

            var fkProducto = Assert.Single(resena.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(Producto));
            Assert.True(fkProducto.IsRequired);
            Assert.Equal(DeleteBehavior.Cascade, fkProducto.DeleteBehavior);

            var fkPedido = Assert.Single(resena.GetForeignKeys(),
                f => f.PrincipalEntityType.ClrType == typeof(Pedido));
            Assert.False(fkPedido.IsRequired);
            Assert.Equal(DeleteBehavior.SetNull, fkPedido.DeleteBehavior);

            // Una fila por (usuario, producto): un segundo guardado edita la misma.
            var unico = Assert.Single(resena.GetIndexes(), i => i.IsUnique);
            Assert.Equal(new[] { nameof(ResenaProducto.UsuarioId), nameof(ResenaProducto.ProductoId) },
                unico.Properties.Select(p => p.Name));

            // El listado público de la ficha filtra por producto.
            Assert.Contains(resena.GetIndexes(),
                i => !i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(ResenaProducto.ProductoId) }));
        }

        private static void AssertConversionATexto(Microsoft.EntityFrameworkCore.Metadata.IReadOnlyProperty propiedad)
        {
            // La conversión se declara por tipo (HasConversion<string>): EF arma el
            // converter en el mapping y el proveedor del valor queda en string.
            Assert.Equal(typeof(string), propiedad.GetProviderClrType());
        }
    }
}
