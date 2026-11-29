using TiendaOnline.Application.Carritos;
using TiendaOnline.Application.Common;
using TiendaOnline.Application.Ofertas;
using TiendaOnline.Application.Productos.Queries;

namespace TiendaOnline.Infrastructure.Services.Carritos
{
    public class CarritoService : ICarritoService
    {
        private readonly ICarritoStorage _storage;
        private readonly IProductoQueryService _productoQueryService;
        private readonly IOfertaQueryService _ofertaQueryService;

        public CarritoService(ICarritoStorage storage, IProductoQueryService productoQueryService, IOfertaQueryService ofertaQueryService)
        {
            _storage = storage;
            _productoQueryService = productoQueryService;
            _ofertaQueryService = ofertaQueryService;
        }

        public async Task<List<ItemCarrito>> ObtenerAsync()
        {
            return await _storage.ObtenerAsync();
        }

        public async Task<int> ObtenerCantidadTotalAsync()
        {
            var carrito = await _storage.ObtenerAsync();
            return carrito.Sum(x => x.Cantidad);
        }

        public async Task<Result> AgregarAsync(int productoId, CancellationToken ct = default)
        {
            var carrito = await _storage.ObtenerAsync();
            var producto = await _productoQueryService.ObtenerProductoAsync(productoId, ct);

            if (producto == null)
                return Result.Failure("Producto no encontrado.");

            if (producto.Stock <= 0)
                return Result.Failure($"No hay stock disponible para {producto.Nombre}.");

            var existente = carrito.FirstOrDefault(x => x.ProductoId == productoId);

            // Precio efectivo: mejor oferta vigente ?? precio de lista.
            // Si el item ya estaba, ValidarStockAsync lo refresca contra BD en cada GET.
            var oferta = await _ofertaQueryService.ObtenerOfertaVigenteAsync(productoId, ct);
            var precioEfectivo = oferta?.PrecioOferta ?? producto.Precio;

            if (existente != null)
            {
                if (existente.Cantidad >= producto.Stock)
                    return Result.Failure($"No hay más stock disponible para {producto.Nombre}.");

                existente.Cantidad++;
            }
            else
            {
                carrito.Add(new ItemCarrito
                {
                    ProductoId = producto.ProductoId,
                    Nombre = producto.Nombre,
                    Precio = precioEfectivo,
                    PrecioLista = producto.Precio,
                    ImagenUrl = producto.ImagenUrl,
                    Cantidad = 1,
                    StockDisponible = producto.Stock
                });
            }

            await _storage.GuardarAsync(carrito);
            return Result.Success();
        }

        public async Task<Result> EliminarAsync(int productoId)
        {
            var carrito = await _storage.ObtenerAsync();
            var item = carrito.FirstOrDefault(x => x.ProductoId == productoId);

            if (item != null)
                carrito.Remove(item);

            await _storage.GuardarAsync(carrito);
            return Result.Success();
        }

        public async Task<Result> ActualizarCantidadAsync(int productoId, int cantidad)
        {
            var carrito = await _storage.ObtenerAsync();
            var item = carrito.FirstOrDefault(x => x.ProductoId == productoId);

            if (item == null)
                return Result.Failure("Producto no encontrado en el carrito.");

            if (cantidad > item.StockDisponible)
                return Result.Failure($"Solo hay {item.StockDisponible} unidades disponibles de {item.Nombre}.");

            item.Cantidad = cantidad;

            await _storage.GuardarAsync(carrito);
            return Result.Success();
        }

        public async Task<Result<ValidacionStockDto>> ValidarStockAsync(CancellationToken ct = default)
        {
            var carrito = await _storage.ObtenerAsync();

            // Carrito vacío: no hay nada que refrescar ni guardar.
            if (carrito.Count == 0)
            {
                return Result<ValidacionStockDto>.Success(new ValidacionStockDto
                {
                    TodoOK = true,
                    Items = carrito
                });
            }

            var itemsSinStock = new List<StockInsuficienteDto>();
            var ids = carrito.Select(x => x.ProductoId);

            // Dos lecturas para todo el carrito: stock+precio y ofertas vigentes.
            // El refresco corre en cada GET y no debe escalar con los ítems.
            var productos = await _productoQueryService.ObtenerStockPorProductosAsync(ids, ct);
            var ofertasVigentes = await _ofertaQueryService.ObtenerOfertasVigentesAsync(ids, ct);

            foreach (var item in carrito)
            {
                if (!productos.TryGetValue(item.ProductoId, out var producto))
                {
                    itemsSinStock.Add(new StockInsuficienteDto
                    {
                        ProductoId = item.ProductoId,
                        Nombre = item.Nombre,
                        CantidadSolicitada = item.Cantidad,
                        StockDisponible = 0
                    });
                    continue;
                }

                if (producto.Stock < item.Cantidad)
                {
                    itemsSinStock.Add(new StockInsuficienteDto
                    {
                        ProductoId = item.ProductoId,
                        Nombre = item.Nombre,
                        CantidadSolicitada = item.Cantidad,
                        StockDisponible = producto.Stock
                    });
                }

                item.StockDisponible = producto.Stock;
                // El precio del carrito es un snapshot del momento en que se agregó:
                // lo refrescamos contra BD con el precio efectivo (mejor oferta vigente ?? lista)
                // para que el subtotal que ve el cliente sea el vigente
                // (el cobro real lo recalcula igual CrearPedidoYPrepararPagoAsync).
                var tieneOferta = ofertasVigentes.TryGetValue(item.ProductoId, out var oferta);
                item.PrecioLista = producto.Precio;
                item.Precio = tieneOferta ? oferta!.PrecioOferta : producto.Precio;
            }

            await _storage.GuardarAsync(carrito);

            var resultado = new ValidacionStockDto
            {
                TodoOK = !itemsSinStock.Any(),
                ItemsSinStock = itemsSinStock,
                Items = carrito
            };

            return Result<ValidacionStockDto>.Success(resultado);
        }

        public async Task VaciarAsync()
        {
            await _storage.LimpiarAsync();
        }
    }
}
