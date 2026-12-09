using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Favoritos.Commands;
using TiendaOnline.Application.Favoritos.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Favoritos
{
    public class FavoritoCommandService : IFavoritoCommandService
    {
        private readonly TiendaContext _context;

        public FavoritoCommandService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<ResultadoFavorito> AlternarAsync(int usuarioId, int productoId, CancellationToken ct = default)
        {
            // Solo productos activos: el corazón no puede guardar algo que la
            // tienda ya no ofrece (misma regla que el catálogo y la ficha).
            var productoActivo = await _context.Productos
                .AsNoTracking()
                .AnyAsync(p => p.ProductoId == productoId && p.Activo, ct);

            if (!productoActivo)
                throw new ProductoNoEncontradoException("El producto ya no está disponible.");

            var existente = await _context.FavoritosUsuarios
                .FirstOrDefaultAsync(f => f.UsuarioId == usuarioId && f.ProductoId == productoId, ct);

            bool esFavorito;
            if (existente is null)
            {
                _context.FavoritosUsuarios.Add(new FavoritoUsuario
                {
                    UsuarioId = usuarioId,
                    ProductoId = productoId,
                    FechaAgregado = DateTime.Now
                });
                esFavorito = true;
            }
            else
            {
                _context.FavoritosUsuarios.Remove(existente);
                esFavorito = false;
            }

            await _context.SaveChangesAsync(ct);

            var cantidad = await _context.FavoritosUsuarios
                .AsNoTracking()
                .CountAsync(f => f.UsuarioId == usuarioId && f.Producto!.Activo, ct);

            return new ResultadoFavorito(esFavorito, cantidad);
        }
    }
}
