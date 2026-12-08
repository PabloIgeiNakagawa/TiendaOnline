using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Caracteristicas.Common;
using TiendaOnline.Application.Caracteristicas.Queries;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Caracteristicas
{
    public class CaracteristicaQueryService : ICaracteristicaQueryService
    {
        private readonly TiendaContext _context;

        public CaracteristicaQueryService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<CaracteristicaCategoriaDto>> ObtenerPorCategoriaAsync(int categoriaId, CancellationToken ct = default)
        {
            return await _context.CaracteristicasCategoria
                .AsNoTracking()
                .Where(c => c.CategoriaId == categoriaId)
                .OrderBy(c => c.Orden)
                .ThenBy(c => c.Nombre)
                .Select(c => new CaracteristicaCategoriaDto(
                    c.CaracteristicaCategoriaId,
                    c.CategoriaId,
                    c.Nombre,
                    c.Orden))
                .ToListAsync(ct);
        }

        public async Task<IEnumerable<CaracteristicaConValorDto>> ObtenerConValoresDeProductoAsync(int categoriaId, int? productoId, CancellationToken ct = default)
        {
            return await _context.CaracteristicasCategoria
                .AsNoTracking()
                .Where(c => c.CategoriaId == categoriaId)
                .OrderBy(c => c.Orden)
                .ThenBy(c => c.Nombre)
                .Select(c => new CaracteristicaConValorDto(
                    c.CaracteristicaCategoriaId,
                    c.Nombre,
                    c.Orden,
                    productoId == null
                        ? null
                        : c.Valores
                            .Where(v => v.ProductoId == productoId)
                            .Select(v => v.Valor)
                            .FirstOrDefault()))
                .ToListAsync(ct);
        }
    }
}
