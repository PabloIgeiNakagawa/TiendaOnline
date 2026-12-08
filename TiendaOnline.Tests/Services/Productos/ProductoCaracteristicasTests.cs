using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Productos.Commands;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.Productos
{
    /// <summary>
    /// Valores de ficha técnica dentro del alta/edición del producto: el set
    /// completo solo se reemplaza cuando el formulario renderizó la sección
    /// (señal del cliente) y cualquier campo ajeno a la categoría rechaza la
    /// operación. Cambiar de categoría descarta los valores viejos siempre.
    /// </summary>
    public class ProductoCaracteristicasTests
    {
        private static Mock<IImagenService> ImagenQueSube()
        {
            var mock = new Mock<IImagenService>();
            mock.Setup(x => x.SubirImagenAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(),
                    It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("https://img.test/producto.png");
            return mock;
        }

        private static AgregarProductoDto DtoAlta(TiendaContext ctx, List<CaracteristicaValorDto> valores)
            => new()
            {
                Nombre = "Producto con ficha",
                Descripcion = "Descripción",
                Precio = 100m,
                Stock = 3,
                CategoriaId = TestDatabase.SeedCategoria(ctx).CategoriaId,
                ImagenStream = Stream.Null,
                NombreArchivo = "principal.png",
                Caracteristicas = valores
            };

        private static EditarProductoDto DtoEdicion(Producto producto,
            bool sincronizar, List<CaracteristicaValorDto>? valores = null)
            => new()
            {
                ProductoId = producto.ProductoId,
                Nombre = producto.Nombre,
                Descripcion = producto.Descripcion,
                Precio = producto.Precio,
                CategoriaId = producto.CategoriaId,
                SincronizarCaracteristicas = sincronizar,
                Caracteristicas = valores
            };

        [Fact]
        public async Task Agregar_ConValores_GuardaLosCamposDeLaCategoria()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Socket");
            var memoria = TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Memoria");
            var dto = DtoAlta(ctx, new List<CaracteristicaValorDto>
            {
                new() { CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId, Valor = "AM5" },
                new() { CaracteristicaCategoriaId = memoria.CaracteristicaCategoriaId, Valor = "  DDR5  " }
            });
            dto.CategoriaId = categoria.CategoriaId;
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            await sut.AgregarProductoAsync(dto);

            using var verify = db.CreateContext();
            var valores = await verify.CaracteristicasProducto.ToListAsync();
            Assert.Equal(2, valores.Count);
            Assert.Equal("AM5", valores.Single(v => v.CaracteristicaCategoriaId == socket.CaracteristicaCategoriaId).Valor);
            Assert.Equal("DDR5", valores.Single(v => v.CaracteristicaCategoriaId == memoria.CaracteristicaCategoriaId).Valor);
        }

        [Fact]
        public async Task Agregar_CampoDeOtraCategoria_LanzaYNoCreaProducto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx, "Propia");
            var otra = TestDatabase.SeedCategoria(ctx, "Ajena");
            var ajeno = TestDatabase.SeedCaracteristicaCategoria(ctx, otra.CategoriaId, "Socket");
            var dto = DtoAlta(ctx, new List<CaracteristicaValorDto>
            {
                new() { CaracteristicaCategoriaId = ajeno.CaracteristicaCategoriaId, Valor = "AM5" }
            });
            dto.CategoriaId = categoria.CategoriaId;
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            var ex = await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.AgregarProductoAsync(dto));

            Assert.Equal("Una de las características no pertenece a la categoría del producto.", ex.Message);
            Assert.Empty(ctx.Productos);
        }

        [Fact]
        public async Task Editar_ConMarcador_ReemplazaYDescartaLosVacios()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            var memoria = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Memoria");
            ctx.CaracteristicasProducto.AddRange(
                new CaracteristicaProducto
                {
                    ProductoId = producto.ProductoId,
                    CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                    Valor = "AM4"
                },
                new CaracteristicaProducto
                {
                    ProductoId = producto.ProductoId,
                    CaracteristicaCategoriaId = memoria.CaracteristicaCategoriaId,
                    Valor = "DDR4"
                });
            ctx.SaveChanges();
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            await sut.EditarProductoAsync(DtoEdicion(producto, sincronizar: true,
            [
                new() { CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId, Valor = "AM5" },
                new() { CaracteristicaCategoriaId = memoria.CaracteristicaCategoriaId, Valor = "  " }
            ]));

            using var verify = db.CreateContext();
            var valores = await verify.CaracteristicasProducto
                .Where(v => v.ProductoId == producto.ProductoId)
                .ToListAsync();
            Assert.Single(valores);
            Assert.Equal(socket.CaracteristicaCategoriaId, valores[0].CaracteristicaCategoriaId);
            Assert.Equal("AM5", valores[0].Valor);
        }

        [Fact]
        public async Task Editar_SinMarcador_ConservaLosValores()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
            {
                ProductoId = producto.ProductoId,
                CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                Valor = "AM5"
            });
            ctx.SaveChanges();
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            // JS caído: el formulario no trae el set y el service no debe tocarlo.
            await sut.EditarProductoAsync(DtoEdicion(producto, sincronizar: false));

            using var verify = db.CreateContext();
            var valor = await verify.CaracteristicasProducto.SingleAsync(v => v.ProductoId == producto.ProductoId);
            Assert.Equal("AM5", valor.Valor);
        }

        [Fact]
        public async Task Editar_CambiaCategoria_DescartaLosValoresViejos()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
            {
                ProductoId = producto.ProductoId,
                CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                Valor = "AM5"
            });
            ctx.SaveChanges();
            var nuevaCategoria = TestDatabase.SeedCategoria(ctx, "Nueva");
            var dto = DtoEdicion(producto, sincronizar: false);
            dto.CategoriaId = nuevaCategoria.CategoriaId;
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            await sut.EditarProductoAsync(dto);

            using var verify = db.CreateContext();
            Assert.False(await verify.CaracteristicasProducto.AnyAsync(v => v.ProductoId == producto.ProductoId));
            var movido = await verify.Productos.SingleAsync(p => p.ProductoId == producto.ProductoId);
            Assert.Equal(nuevaCategoria.CategoriaId, movido.CategoriaId);
        }

        [Fact]
        public async Task Editar_CampoDeOtraCategoria_LanzaYValoresIntactos()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
            {
                ProductoId = producto.ProductoId,
                CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                Valor = "AM5"
            });
            ctx.SaveChanges();
            var otra = TestDatabase.SeedCategoria(ctx, "Ajena");
            var ajeno = TestDatabase.SeedCaracteristicaCategoria(ctx, otra.CategoriaId, "Memoria");
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.EditarProductoAsync(DtoEdicion(producto, sincronizar: true,
                [
                    new() { CaracteristicaCategoriaId = ajeno.CaracteristicaCategoriaId, Valor = "DDR5" }
                ])));

            using var verify = db.CreateContext();
            var valor = await verify.CaracteristicasProducto.SingleAsync(v => v.ProductoId == producto.ProductoId);
            Assert.Equal("AM5", valor.Valor);
        }

        [Fact]
        public async Task Editar_CampoDeOtraCategoria_NoTocaLasImagenes()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var otra = TestDatabase.SeedCategoria(ctx, "Ajena imagen");
            var ajeno = TestDatabase.SeedCaracteristicaCategoria(ctx, otra.CategoriaId, "Memoria");
            var imagenes = new Mock<IImagenService>();
            imagenes.Setup(x => x.SubirImagenAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(),
                    It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("https://img.test/nueva.png");
            var sut = Sut.ProductoCommand(ctx, imagenes);
            var dto = DtoEdicion(producto, sincronizar: true,
            [
                new() { CaracteristicaCategoriaId = ajeno.CaracteristicaCategoriaId, Valor = "DDR5" }
            ]);
            dto.ImagenStream = Stream.Null;
            dto.NombreArchivo = "nueva.png";

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.EditarProductoAsync(dto));

            // La validación de la ficha corre antes de tocar Cloudinary: la imagen
            // vigente sigue viva y no queda una subida huérfana.
            imagenes.Verify(x => x.BorrarImagenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            imagenes.Verify(x => x.SubirImagenAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Agregar_CampoDeOtraCategoria_NoSubeImagenes()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx, "Propia sin subida");
            var otra = TestDatabase.SeedCategoria(ctx, "Ajena sin subida");
            var ajeno = TestDatabase.SeedCaracteristicaCategoria(ctx, otra.CategoriaId, "Socket");
            var imagenes = new Mock<IImagenService>();
            var dto = DtoAlta(ctx, new List<CaracteristicaValorDto>
            {
                new() { CaracteristicaCategoriaId = ajeno.CaracteristicaCategoriaId, Valor = "AM5" }
            });
            dto.CategoriaId = categoria.CategoriaId;
            var sut = Sut.ProductoCommand(ctx, imagenes);

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.AgregarProductoAsync(dto));

            imagenes.Verify(x => x.SubirImagenAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Empty(ctx.Productos);
        }

        [Fact]
        public async Task Editar_ValorMayorA200_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            var sut = Sut.ProductoCommand(ctx, ImagenQueSube());

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.EditarProductoAsync(DtoEdicion(producto, sincronizar: true,
                [
                    new() { CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId, Valor = new string('x', 201) }
                ])));
        }
    }
}
