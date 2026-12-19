using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using TiendaOnline.Application.Seguridad;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Auth
{
    public class DosFactoresService : IDosFactoresService
    {
        private const int CantidadCodigosRecuperacion = 10;

        private readonly TiendaContext _context;
        private readonly IPasswordHasher<Usuario> _passwordHasher;

        public DosFactoresService(TiendaContext context, IPasswordHasher<Usuario> passwordHasher)
        {
            _context = context;
            _passwordHasher = passwordHasher;
        }

        public Task<bool> EstaHabilitadoAsync(int usuarioId, CancellationToken ct = default)
            => _context.Usuarios
                .AsNoTracking()
                .AnyAsync(u => u.UsuarioId == usuarioId && u.DosFactoresHabilitado, ct);

        public async Task<ConfiguracionDosFactoresDto> GenerarConfiguracionAsync(int usuarioId, CancellationToken ct = default)
        {
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.UsuarioId == usuarioId && u.Activo)
                .Select(u => new { u.Email })
                .FirstOrDefaultAsync(ct);

            if (usuario is null)
                throw new UsuarioNoEncontradoException("El usuario no existe.");

            var secreto = Totp.GenerarSecreto();
            return new ConfiguracionDosFactoresDto(secreto, Totp.GenerarUri(secreto, usuario.Email));
        }

        public async Task<List<string>> ConfirmarActivacionAsync(
            int usuarioId, string secreto, string codigo, CancellationToken ct = default)
        {
            var usuario = await _context.Usuarios.FirstOrDefaultAsync(u => u.UsuarioId == usuarioId, ct);
            if (usuario is null)
                throw new UsuarioNoEncontradoException("El usuario no existe.");

            if (!Totp.CodigoValido(secreto, codigo))
                throw new CodigoDosFactoresInvalidoException("El código no es válido o ya expiró.");

            usuario.TotpSecret = secreto;
            usuario.DosFactoresHabilitado = true;

            // Re-confirmar regenera todo: los códigos viejos mueren con el alta nueva.
            var anteriores = await _context.CodigosRecuperacion
                .Where(c => c.UsuarioId == usuarioId)
                .ToListAsync(ct);
            _context.CodigosRecuperacion.RemoveRange(anteriores);

            var codigos = Enumerable.Range(0, CantidadCodigosRecuperacion)
                .Select(_ => CodigoDeRecuperacion.Generar())
                .ToList();

            foreach (var codigoPlano in codigos)
            {
                _context.CodigosRecuperacion.Add(new CodigoRecuperacion
                {
                    UsuarioId = usuarioId,
                    CodigoHash = CodigoDeRecuperacion.Hashear(codigoPlano)
                });
            }

            await _context.SaveChangesAsync(ct);
            return codigos;
        }

        public async Task DesactivarAsync(int usuarioId, string password, CancellationToken ct = default)
        {
            var usuario = await _context.Usuarios.FirstOrDefaultAsync(u => u.UsuarioId == usuarioId, ct);
            if (usuario is null)
                throw new UsuarioNoEncontradoException("El usuario no existe.");

            var verificacion = _passwordHasher.VerifyHashedPassword(usuario, usuario.Contrasena, password);
            if (verificacion == PasswordVerificationResult.Failed)
                throw new PasswordActualIncorrectaException("La contraseña actual es incorrecta.");

            usuario.DosFactoresHabilitado = false;
            usuario.TotpSecret = null;

            var codigos = await _context.CodigosRecuperacion
                .Where(c => c.UsuarioId == usuarioId)
                .ToListAsync(ct);
            _context.CodigosRecuperacion.RemoveRange(codigos);

            await _context.SaveChangesAsync(ct);
        }

        public async Task<bool> ValidarCodigoAsync(int usuarioId, string codigo, CancellationToken ct = default)
        {
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.UsuarioId == usuarioId, ct);

            if (usuario is null || !usuario.DosFactoresHabilitado || string.IsNullOrEmpty(usuario.TotpSecret))
                return false;

            if (Totp.CodigoValido(usuario.TotpSecret, codigo))
                return true;

            // Código de recuperación: hash guardado, un solo uso. El hash se
            // compara con tiempo constante para no filtrar el código por timing.
            var hashBuscado = Convert.FromHexString(CodigoDeRecuperacion.Hashear(codigo));
            var codigos = await _context.CodigosRecuperacion
                .AsNoTracking()
                .Where(c => c.UsuarioId == usuarioId && !c.Usado)
                .ToListAsync(ct);

            var usado = codigos.FirstOrDefault(c =>
            {
                var hashGuardado = Convert.FromHexString(c.CodigoHash);
                return hashGuardado.Length == hashBuscado.Length
                    && CryptographicOperations.FixedTimeEquals(hashGuardado, hashBuscado);
            });

            if (usado is null) return false;

            // Claim atómico del código: dos logins simultáneos con el mismo código
            // de recuperación no pueden pasar los dos; el que llega segundo actualiza
            // 0 filas y queda rechazado.
            var filas = await _context.CodigosRecuperacion
                .Where(c => c.CodigoRecuperacionId == usado.CodigoRecuperacionId && !c.Usado)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Usado, true)
                    .SetProperty(c => c.FechaUso, DateTime.Now), ct);
            return filas > 0;
        }
    }
}
