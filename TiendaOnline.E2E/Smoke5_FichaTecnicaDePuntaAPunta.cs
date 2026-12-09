using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using TiendaOnline.Domain.Entities;
using static Microsoft.Playwright.Assertions;

namespace TiendaOnline.E2E
{
    /// <summary>
    /// Smoke test 5: la ficha técnica de punta a punta con el browser real. El admin
    /// define un campo para una categoría hoja, da de alta un producto eligiendo esa
    /// categoría (el JS pide los campos y los renderiza), carga el valor con el
    /// archivo de imagen y la ficha pública muestra la tabla de especificaciones.
    /// Cubre el tramo dinámico que los asserts de HTML no ven: fetch de
    /// PorCategoria, render de los inputs y POST del formulario completo.
    /// </summary>
    [Collection("E2E")]
    public class Smoke5_FichaTecnicaDePuntaAPunta
    {
        private readonly E2EFixture _fixture;

        public Smoke5_FichaTecnicaDePuntaAPunta(E2EFixture fixture)
        {
            _fixture = fixture;
        }

        [Fact]
        public async Task AdminDefineCampo_AltaDeProductoConValor_YFichaPublicaMuestraLaTabla()
        {
            var sufijo = Guid.NewGuid().ToString("N")[..6];
            var nombreCampo = $"Socket E2E {sufijo}";
            var valor = $"AM5-{sufijo}";
            var nombreProducto = $"Notebook Ficha E2E {sufijo}";

            // Categoría hoja (padre + hija sin nietas): es la única donde el alta de
            // producto acepta guardar, la misma regla que valida el panel.
            var hojaId = _fixture.ConDb(ctx =>
            {
                var padre = new Categoria { Nombre = $"Hardware E2E {sufijo}" };
                ctx.Categorias.Add(padre);
                ctx.SaveChanges();

                var hoja = new Categoria
                {
                    Nombre = $"Notebooks E2E {sufijo}",
                    CategoriaPadreId = padre.CategoriaId
                };
                ctx.Categorias.Add(hoja);
                ctx.SaveChanges();
                return hoja.CategoriaId;
            });

            var contexto = await _fixture.CrearContextoAsync();
            var page = await contexto.NewPageAsync();

            await CapturasDeFalla.SiFallaAsync(page, "smoke5", async () =>
            {
                await _fixture.LoginAsync(page, E2EFixture.EmailAdmin);
                await page.WaitForURLAsync("**/admin");

                // 1) El admin define el campo para la categoría hoja.
                await page.GotoAsync($"{_fixture.BaseUrl}/admin/caracteristicas");
                await page.SelectOptionAsync("#categoriaId", hojaId.ToString());
                await page.ClickAsync("button:has-text(\"Ver campos\")");
                await page.WaitForURLAsync("**/admin/caracteristicas?categoriaId=*");

                await page.FillAsync("#nombreNuevo", nombreCampo);
                await page.FillAsync("#ordenNuevo", "1");
                await page.Locator("button:has-text(\"Agregar\")").ClickAsync();
                await Expect(page.GetByText($"La característica \"{nombreCampo}\" se agregó.")).ToBeVisibleAsync();
                // El nombre vive en el input de edición de la fila, no como texto.
                await Expect(page.Locator("input[aria-label=\"Nombre del campo\"]")).ToHaveValueAsync(nombreCampo);

                // 2) Alta de producto: al elegir la categoría el JS pide los campos y
                // renderiza el input; se completa el valor y se sube la imagen.
                await page.GotoAsync($"{_fixture.BaseUrl}/admin/productos/AgregarProducto");
                await page.FillAsync("#nombre", nombreProducto);
                await page.FillAsync("#descripcion", "Producto creado por el smoke test de ficha técnica");
                await page.SelectOptionAsync("#categoria", hojaId.ToString());

                var inputValor = page.Locator("input[name=\"Caracteristicas[0].Valor\"]");
                await Expect(inputValor).ToBeVisibleAsync();
                await inputValor.FillAsync(valor);

                await page.SetInputFilesAsync("#imagenArchivo", new FilePayload
                {
                    Name = "producto-e2e.png",
                    MimeType = "image/png",
                    // PNG 1x1 válido: el fake de Cloudinary no mira el contenido, pero
                    // un archivo real mantiene el mismo camino del form multipart.
                    Buffer = Convert.FromBase64String(
                        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII=")
                });
                await page.FillAsync("#precio", "1500");
                await page.FillAsync("#stock", "3");
                await page.ClickAsync("#btnSubmit");

                await page.WaitForURLAsync("**/admin/productos/Catalogo*");
                await Expect(page.GetByText("Producto creado correctamente.")).ToBeVisibleAsync();
            });

            await contexto.DisposeAsync();

            // 3) La base guardó el producto con su valor y la ficha pública lo muestra.
            var (productoId, valorGuardado) = _fixture.ConDb(ctx =>
            {
                var producto = ctx.Productos
                    .Include(p => p.Caracteristicas)
                        .ThenInclude(c => c.CaracteristicaCategoria)
                    .AsNoTracking()
                    .Single(p => p.Nombre == nombreProducto);
                var caracteristica = Assert.Single(producto.Caracteristicas);
                Assert.Equal(nombreCampo, caracteristica.CaracteristicaCategoria.Nombre);
                return (producto.ProductoId, caracteristica.Valor);
            });
            Assert.Equal(valor, valorGuardado);

            var contextoFicha = await _fixture.CrearContextoAsync();
            var paginaFicha = await contextoFicha.NewPageAsync();
            await paginaFicha.GotoAsync($"{_fixture.BaseUrl}/Productos/Detalles?id={productoId}");
            await Expect(paginaFicha.GetByText("Especificaciones técnicas")).ToBeVisibleAsync();
            await Expect(paginaFicha.Locator("table")).ToContainTextAsync(nombreCampo);
            await Expect(paginaFicha.Locator("table")).ToContainTextAsync(valor);
            await contextoFicha.DisposeAsync();
        }
    }
}
