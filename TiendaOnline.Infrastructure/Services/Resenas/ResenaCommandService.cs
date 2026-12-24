using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Resenas.Commands;
using TiendaOnline.Application.Resenas.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Resenas
{
    public class ResenaCommandService : IResenaCommandService
    {
        private const int LargoMaximoComentario = 1000;

        private readonly TiendaContext _context;

        public ResenaCommandService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<ResultadoResena> GuardarAsync(int usuarioId, GuardarResenaDto dto, CancellationToken ct = default)
        {
            // Solo productos activos: la ficha de una baja lógica no existe.
            var productoActivo = await _context.Productos
                .AsNoTracking()
                .AnyAsync(p => p.ProductoId == dto.ProductoId && p.Activo, ct);

            if (!productoActivo)
                throw new ProductoNoEncontradoException("El producto ya no está disponible.");

            if (dto.Puntuacion < 1 || dto.Puntuacion > 5)
                throw new ResenaNoValidaException("La puntuación debe estar entre 1 y 5 estrellas.");

            var comentario = string.IsNullOrWhiteSpace(dto.Comentario) ? null : dto.Comentario.Trim();
            if (comentario is not null && comentario.Length > LargoMaximoComentario)
                throw new ResenaNoValidaException($"El comentario no puede superar los {LargoMaximoComentario} caracteres.");

            // Guard de compra: solo reseña quien recibió el producto. Un pedido
            // reembolsado después de la entrega ya no cuenta como compra conservada.
            var pedidoId = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.UsuarioId == usuarioId
                    && p.Estado == EstadoPedido.Entregado
                    && p.EstadoPago == EstadoPago.Aprobado
                    && p.DetallesPedido.Any(d => d.ProductoId == dto.ProductoId))
                .OrderByDescending(p => p.FechaEntrega)
                .ThenByDescending(p => p.PedidoId)
                .Select(p => (int?)p.PedidoId)
                .FirstOrDefaultAsync(ct);

            if (pedidoId is null)
                throw new ResenaNoValidaException("Solo podés reseñar productos que hayas comprado y recibido.");

            // Una reseña por (usuario, producto): si ya existe, el guardado la edita.
            var existente = await _context.ResenasProducto
                .FirstOrDefaultAsync(r => r.UsuarioId == usuarioId && r.ProductoId == dto.ProductoId, ct);

            if (existente is null)
            {
                _context.ResenasProducto.Add(new ResenaProducto
                {
                    UsuarioId = usuarioId,
                    ProductoId = dto.ProductoId,
                    PedidoId = pedidoId,
                    Puntuacion = dto.Puntuacion,
                    Comentario = comentario,
                    FechaCreacion = DateTime.Now
                });
            }
            else
            {
                existente.Puntuacion = dto.Puntuacion;
                existente.Comentario = comentario;
                existente.PedidoId = pedidoId;
                existente.FechaEdicion = DateTime.Now;
            }

            await _context.SaveChangesAsync(ct);

            return new ResultadoResena(existente is null);
        }
    }
}
