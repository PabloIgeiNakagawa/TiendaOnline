using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.Caracteristicas.Commands;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Caracteristicas
{
    public class CaracteristicaCommandService : ICaracteristicaCommandService
    {
        private readonly TiendaContext _context;
        private readonly ILogger<CaracteristicaCommandService> _logger;

        public CaracteristicaCommandService(TiendaContext context, ILogger<CaracteristicaCommandService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task CrearAsync(int categoriaId, string nombre, int orden, CancellationToken ct = default)
        {
            var nombreNormalizado = ValidarNombre(nombre);
            ValidarOrden(orden);

            var categoriaExiste = await _context.Categorias
                .AnyAsync(c => c.CategoriaId == categoriaId, ct);
            if (!categoriaExiste)
                throw new CaracteristicaNoValidaException("La categoría indicada no existe.");

            await VerificarDuplicadoAsync(nombreNormalizado, categoriaId, null, ct);

            var caracteristica = new CaracteristicaCategoria
            {
                CategoriaId = categoriaId,
                Nombre = nombreNormalizado,
                Orden = orden
            };

            _context.CaracteristicasCategoria.Add(caracteristica);
            await _context.SaveChangesAsync(ct);

            _logger.LogInformation("Característica {CaracteristicaCategoriaId} agregada a categoría {CategoriaId}: {Nombre} (orden {Orden})",
                caracteristica.CaracteristicaCategoriaId, categoriaId, caracteristica.Nombre, caracteristica.Orden);
        }

        public async Task EditarAsync(int caracteristicaCategoriaId, string nombre, int orden, CancellationToken ct = default)
        {
            var nombreNormalizado = ValidarNombre(nombre);
            ValidarOrden(orden);

            var caracteristica = await _context.CaracteristicasCategoria
                .FirstOrDefaultAsync(c => c.CaracteristicaCategoriaId == caracteristicaCategoriaId, ct);
            if (caracteristica is null)
                throw new CaracteristicaNoValidaException("La característica indicada no existe.");

            await VerificarDuplicadoAsync(nombreNormalizado, caracteristica.CategoriaId, caracteristicaCategoriaId, ct);

            caracteristica.Nombre = nombreNormalizado;
            caracteristica.Orden = orden;
            await _context.SaveChangesAsync(ct);

            _logger.LogInformation("Característica {CaracteristicaCategoriaId} editada: {Nombre} (orden {Orden})",
                caracteristica.CaracteristicaCategoriaId, caracteristica.Nombre, caracteristica.Orden);
        }

        public async Task EliminarAsync(int caracteristicaCategoriaId, CancellationToken ct = default)
        {
            var caracteristica = await _context.CaracteristicasCategoria
                .FirstOrDefaultAsync(c => c.CaracteristicaCategoriaId == caracteristicaCategoriaId, ct);
            if (caracteristica is null)
                throw new CaracteristicaNoValidaException("La característica indicada no existe.");

            _context.CaracteristicasCategoria.Remove(caracteristica);
            await _context.SaveChangesAsync(ct);

            _logger.LogInformation("Característica {CaracteristicaCategoriaId} eliminada con sus valores de producto",
                caracteristicaCategoriaId);
        }

        private async Task VerificarDuplicadoAsync(string nombre, int categoriaId, int? excluirId, CancellationToken ct)
        {
            // Match case-insensitive y con trim: el índice único de SQL Server
            // compara así (collation CI); SQLite no, y el guard mantiene la misma
            // regla en ambos motores.
            var normalizado = nombre.ToLower();

            var duplicado = await _context.CaracteristicasCategoria
                .AnyAsync(c => c.CategoriaId == categoriaId
                    && (excluirId == null || c.CaracteristicaCategoriaId != excluirId)
                    && c.Nombre.Trim().ToLower() == normalizado, ct);

            if (duplicado)
                throw new CaracteristicaNoValidaException("Ya existe una característica con ese nombre en la categoría.");
        }

        private static string ValidarNombre(string nombre)
        {
            var limpio = (nombre ?? string.Empty).Trim();

            if (limpio.Length == 0)
                throw new CaracteristicaNoValidaException("El nombre de la característica es obligatorio.");

            if (limpio.Length > 100)
                throw new CaracteristicaNoValidaException("El nombre de la característica no puede superar los 100 caracteres.");

            return limpio;
        }

        private static void ValidarOrden(int orden)
        {
            if (orden < 0)
                throw new CaracteristicaNoValidaException("El orden no puede ser negativo.");
        }
    }
}
