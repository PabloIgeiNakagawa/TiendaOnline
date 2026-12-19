using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Productos.Commands;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Productos
{
    public class ProductoCommandService : IProductoCommandService
    {
        private readonly TiendaContext _context;
        private readonly IImagenService _imagenService;
        private readonly ILogger<ProductoCommandService> _logger;

        // Tope de la galería (principal + extras): cada imagen consume capacidad
        // del plan de Cloudinary, igual que el clamp de dimensiones de subida.
        private const int MaxImagenesPorProducto = 6;

        public ProductoCommandService(TiendaContext context, IImagenService imagenService, ILogger<ProductoCommandService> logger)
        {
            _context = context;
            _imagenService = imagenService;
            _logger = logger;
        }

        public async Task AgregarProductoAsync(AgregarProductoDto dto, CancellationToken ct = default)
        {
            var extras = dto.ImagenesAdicionales ?? new List<ArchivoImagenDto>();

            if (extras.Count + 1 > MaxImagenesPorProducto)
                throw new ImagenNoValidaException($"El producto admite hasta {MaxImagenesPorProducto} imágenes (principal + adicionales).");

            var nuevoProducto = new Producto
            {
                Nombre = dto.Nombre,
                Descripcion = dto.Descripcion,
                Precio = dto.Precio,
                Stock = dto.Stock,
                CategoriaId = dto.CategoriaId,
                ImagenUrl = "/img/no-image.png",
                Activo = true
            };

            // Los valores de ficha técnica (opcionales) se validan antes de subir
            // archivos: cualquier id ajeno a la categoría corta el alta sin dejar
            // imágenes huérfanas en Cloudinary.
            await SincronizarCaracteristicasAsync(nuevoProducto, dto.CategoriaId, dto.Caracteristicas,
                reemplazar: true, ct);

            if (dto.ImagenStream != null)
            {
                var urlPrincipal = await _imagenService.SubirImagenAsync(dto.ImagenStream, dto.NombreArchivo ?? "producto", "Productos", 800, 800, ct);
                if (!string.IsNullOrEmpty(urlPrincipal))
                    nuevoProducto.ImagenUrl = urlPrincipal;
            }

            // Extras en el orden de subida (Orden 1..n; la principal no vive en la
            // tabla). Si una subida explota, el producto nunca se guarda: quedan
            // huérfanas en Cloudinary, igual que si fallara la principal (comportamiento de siempre).
            var orden = 0;
            foreach (var extra in extras)
            {
                var url = await _imagenService.SubirImagenAsync(extra.Stream, extra.NombreArchivo, "Productos", 800, 800, ct);
                if (!string.IsNullOrEmpty(url))
                {
                    orden++;
                    nuevoProducto.Imagenes.Add(new ProductoImagen { Url = url, Orden = orden });
                }
            }

            _context.Productos.Add(nuevoProducto);
            await _context.SaveChangesAsync(ct);
        }

        public async Task EditarProductoAsync(EditarProductoDto dto, CancellationToken ct = default)
        {
            var producto = await _context.Productos
                .Include(p => p.Imagenes)
                .Include(p => p.Caracteristicas)
                .FirstOrDefaultAsync(p => p.ProductoId == dto.ProductoId, ct);
            if (producto == null) throw new ProductoNoEncontradoException("El producto indicado no existe.");

            // El tope de imágenes se valida antes de tocar Cloudinary: sumar una
            // extra de más no puede borrar la principal vigente.
            var extrasNuevas = dto.ImagenesAdicionalesNuevas ?? new List<ArchivoImagenDto>();
            if (extrasNuevas.Count + producto.Imagenes.Count + 1 > MaxImagenesPorProducto)
                throw new ImagenNoValidaException($"El producto admite hasta {MaxImagenesPorProducto} imágenes (principal + adicionales).");

            // Un cambio de categoría descarta los valores de la categoría vieja
            // aunque el cliente no haya renderizado la sección; con la señal del
            // cliente se reemplaza el set completo de la categoría nueva. Se
            // valida antes de tocar imágenes: un campo inválido no debe borrar la
            // imagen vigente ni subir archivos que después no se guardan.
            await SincronizarCaracteristicasAsync(producto, dto.CategoriaId, dto.Caracteristicas,
                dto.SincronizarCaracteristicas, ct);

            // La nueva se sube ANTES de borrar la vieja: si la subida falla o
            // devuelve null, la vigente (URL y archivo en Cloudinary) queda intacta.
            string? publicIdViejo = null;
            if (dto.ImagenStream != null)
            {
                var urlNueva = await _imagenService.SubirImagenAsync(dto.ImagenStream, dto.NombreArchivo ?? "producto", "Productos", 800, 800, ct);
                if (!string.IsNullOrEmpty(urlNueva))
                {
                    if (!string.IsNullOrEmpty(producto.ImagenUrl) && !producto.ImagenUrl.Contains("no-image.png"))
                        publicIdViejo = _imagenService.ExtraerPublicIdDesdeUrl(producto.ImagenUrl);

                    producto.ImagenUrl = urlNueva;
                }
            }

            // Extras nuevas: se suman a la galería sin tocar las existentes.
            var orden = producto.Imagenes.Count;
            foreach (var extra in extrasNuevas)
            {
                var url = await _imagenService.SubirImagenAsync(extra.Stream, extra.NombreArchivo, "Productos", 800, 800, ct);
                if (!string.IsNullOrEmpty(url))
                {
                    orden++;
                    producto.Imagenes.Add(new ProductoImagen { Url = url, Orden = orden });
                }
            }

            producto.Nombre = dto.Nombre;
            producto.Descripcion = dto.Descripcion;
            producto.Precio = dto.Precio;
            producto.CategoriaId = dto.CategoriaId;

            await _context.SaveChangesAsync(ct);

            // La baja en Cloudinary va después del commit y es best-effort: si falla,
            // la fila ya apunta a la imagen nueva (el archivo viejo puede quedar huérfano).
            if (!string.IsNullOrEmpty(publicIdViejo))
            {
                try
                {
                    await _imagenService.BorrarImagenAsync(publicIdViejo, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "No se pudo borrar la imagen anterior ({PublicId}) del producto {ProductoId}", publicIdViejo, producto.ProductoId);
                }
            }
        }

        /// <summary>
        /// Sincroniza los valores de ficha técnica del producto con la categoría
        /// elegida. Las filas de otra categoría se descartan siempre (bajo la
        /// categoría nueva no significan nada); con reemplazar = true se aplica
        /// el set completo del formulario, que puede traer valores vacíos.
        /// </summary>
        private async Task SincronizarCaracteristicasAsync(
            Producto producto,
            int categoriaId,
            List<CaracteristicaValorDto>? valores,
            bool reemplazar,
            CancellationToken ct)
        {
            var existentes = producto.Caracteristicas
                .ToDictionary(c => c.CaracteristicaCategoriaId);

            var idsDeLaCategoria = await _context.CaracteristicasCategoria
                .Where(c => c.CategoriaId == categoriaId)
                .Select(c => c.CaracteristicaCategoriaId)
                .ToListAsync(ct);

            var idsValidos = idsDeLaCategoria.ToHashSet();

            foreach (var ajena in existentes.Values
                .Where(v => !idsValidos.Contains(v.CaracteristicaCategoriaId))
                .ToList())
            {
                _context.CaracteristicasProducto.Remove(ajena);
                existentes.Remove(ajena.CaracteristicaCategoriaId);
            }

            if (!reemplazar)
                return;

            var normalizados = new Dictionary<int, string>();

            foreach (var valor in valores ?? new List<CaracteristicaValorDto>())
            {
                if (!idsValidos.Contains(valor.CaracteristicaCategoriaId))
                    throw new CaracteristicaNoValidaException("Una de las características no pertenece a la categoría del producto.");

                var limpio = (valor.Valor ?? string.Empty).Trim();
                if (limpio.Length == 0)
                    continue;

                if (limpio.Length > 200)
                    throw new CaracteristicaNoValidaException("El valor de una característica no puede superar los 200 caracteres.");

                if (!normalizados.TryAdd(valor.CaracteristicaCategoriaId, limpio))
                    throw new CaracteristicaNoValidaException("Hay una característica repetida en el formulario.");
            }

            // Un valor vacío en el form equivale a borrar la fila: la ficha no
            // muestra campos sin valor.
            foreach (var sinValor in existentes.Values
                .Where(v => !normalizados.ContainsKey(v.CaracteristicaCategoriaId))
                .ToList())
            {
                _context.CaracteristicasProducto.Remove(sinValor);
                existentes.Remove(sinValor.CaracteristicaCategoriaId);
            }

            foreach (var (caracteristicaCategoriaId, valor) in normalizados)
            {
                if (existentes.TryGetValue(caracteristicaCategoriaId, out var fila))
                {
                    fila.Valor = valor;
                }
                else
                {
                    producto.Caracteristicas.Add(new CaracteristicaProducto
                    {
                        CaracteristicaCategoriaId = caracteristicaCategoriaId,
                        Valor = valor
                    });
                }
            }
        }

        public async Task EliminarImagenAsync(int productoId, int imagenId, CancellationToken ct = default)
        {
            // El par (producto, imagen) de la ruta es el único que autoriza: una
            // imagen de otro producto no se ve ni se borra por acá.
            var imagen = await _context.ImagenesProducto
                .FirstOrDefaultAsync(i => i.ProductoImagenId == imagenId && i.ProductoId == productoId, ct);

            if (imagen == null)
                throw new ImagenNoValidaException("La imagen no existe o no pertenece a este producto.");

            var publicId = _imagenService.ExtraerPublicIdDesdeUrl(imagen.Url);

            _context.ImagenesProducto.Remove(imagen);
            await _context.SaveChangesAsync(ct);

            // La baja en Cloudinary va después del commit y es best-effort: si falla,
            // la fila ya no existe y la galería no queda con una imagen rota.
            if (!string.IsNullOrEmpty(publicId))
            {
                try
                {
                    await _imagenService.BorrarImagenAsync(publicId, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "No se pudo borrar la imagen {PublicId} del producto {ProductoId} en Cloudinary", publicId, productoId);
                }
            }
        }

        public async Task DarAltaProductoAsync(int productoId, CancellationToken ct = default)
        {
            var producto = await _context.Productos.FindAsync(productoId, ct);
            if (producto == null) throw new ProductoNoEncontradoException("El producto indicado no existe.");

            producto.Activo = true;

            await _context.SaveChangesAsync(ct);
        }

        public async Task DarBajaProductoAsync(int productoId, CancellationToken ct = default)
        {
            var producto = await _context.Productos.FindAsync(productoId, ct);
            if (producto == null) throw new ProductoNoEncontradoException("El producto indicado no existe.");

            producto.Activo = false;

            await _context.SaveChangesAsync(ct);
        }
    }
}