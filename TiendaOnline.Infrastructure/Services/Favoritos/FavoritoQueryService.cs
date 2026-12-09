using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Favoritos.Common;
using TiendaOnline.Application.Favoritos.Queries;
using TiendaOnline.Application.Ofertas;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Favoritos
{
    public class FavoritoQueryService : IFavoritoQueryService
    {
        private readonly TiendaContext _context;
        private readonly IOfertaQueryService _ofertaQueryService;

        public FavoritoQueryService(TiendaContext context, IOfertaQueryService ofertaQueryService)
        {
            _context = context;
            _ofertaQueryService = ofertaQueryService;
        }

        public async Task<List<FavoritoDto>> ObtenerFavoritosAsync(int usuarioId, CancellationToken ct = default)
        {
            // Solo productos activos: si el producto se dio de baja, la fila queda
            // en la base pero no se muestra ni cuenta en el badge.
            var filas = await _context.FavoritosUsuarios
                .AsNoTracking()
                .Where(f => f.UsuarioId == usuarioId && f.Producto!.Activo)
                .OrderByDescending(f => f.FechaAgregado)
                .ThenByDescending(f => f.FavoritoUsuarioId)
                .Select(f => new FavoritoDto(
                    f.ProductoId,
                    f.Producto!.Nombre,
                    f.Producto.Precio,
                    null,
                    null,
                    f.Producto.ImagenUrl,
                    f.Producto.Stock,
                    f.Producto.Categoria!.Nombre))
                .ToListAsync(ct);

            // Precio efectivo de todas las cards en una sola query (misma regla
            // del catálogo: mejor oferta vigente ?? precio de lista).
            var ofertas = await _ofertaQueryService.ObtenerOfertasVigentesAsync(
                filas.Select(f => f.ProductoId), ct);

            return filas
                .Select(f => ofertas.TryGetValue(f.ProductoId, out var oferta)
                    ? f with { PrecioOferta = oferta.PrecioOferta, FechaFinOferta = oferta.FechaFin }
                    : f)
                .ToList();
        }

        public async Task<HashSet<int>> ObtenerIdsFavoritosAsync(int usuarioId, CancellationToken ct = default)
        {
            var ids = await _context.FavoritosUsuarios
                .AsNoTracking()
                .Where(f => f.UsuarioId == usuarioId && f.Producto!.Activo)
                .Select(f => f.ProductoId)
                .ToListAsync(ct);

            return ids.ToHashSet();
        }

        public Task<int> ContarAsync(int usuarioId, CancellationToken ct = default)
            => _context.FavoritosUsuarios
                .AsNoTracking()
                .CountAsync(f => f.UsuarioId == usuarioId && f.Producto!.Activo, ct);

        public Task<bool> EsFavoritoAsync(int usuarioId, int productoId, CancellationToken ct = default)
            => _context.FavoritosUsuarios
                .AsNoTracking()
                .AnyAsync(f => f.UsuarioId == usuarioId && f.ProductoId == productoId, ct);
    }
}
