using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Auth;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Auth
{
    public class AuthService : IAuthService
    {
        private readonly TiendaContext _context;
        private readonly IPasswordHasher<Usuario> _passwordHasher;

        // Hash válido generado una sola vez: el login de un email inexistente
        // verifica contra él para que el tiempo de respuesta no delate cuentas.
        private static readonly Lazy<string> HashDummy = new(() =>
            new PasswordHasher<Usuario>().HashPassword(new Usuario(), "timing-equalization-dummy"));

        public AuthService(TiendaContext context, IPasswordHasher<Usuario> passwordHasher)
        {
            _context = context;
            _passwordHasher = passwordHasher;
        }

        private static string NormalizarEmail(string email) => email.Trim().ToLowerInvariant();

        public async Task<UsuarioDto?> ValidarCredencialesAsync(string email, string password, CancellationToken ct = default)
        {
            var emailNormalizado = NormalizarEmail(email);
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email == emailNormalizado && u.Activo, ct);
            if (usuario == null)
            {
                // Mismo trabajo de hashing que un login real (anti-enumeración por timing).
                _passwordHasher.VerifyHashedPassword(new Usuario(), HashDummy.Value, password);
                return null;
            }

            var resultado = _passwordHasher.VerifyHashedPassword(usuario, usuario.Contrasena, password);
            if (resultado == PasswordVerificationResult.Failed) return null;

            return Mapear(usuario);
        }

        public async Task RegisterAsync(RegisterDto model, bool permitirRolPersonalizado = false, CancellationToken ct = default)
        {
            model.Email = NormalizarEmail(model.Email);

            if (await _context.Usuarios.AnyAsync(u => u.Email == model.Email, ct))
                throw new EmailDuplicadoException(model.Email);

            var nuevoUsuario = new Usuario
            {
                Nombre = model.Nombre,
                Apellido = model.Apellido,
                Email = model.Email,
                Telefono = model.Telefono,
                FechaNacimiento = model.FechaNacimiento,
                // Seguridad: el rol del cliente SOLO se respeta si el caller (controller admin)
                // lo pidió explícito con permitirRolPersonalizado. El resto cae a Usuario.
                Rol = permitirRolPersonalizado ? (Rol)model.RolId : Rol.Usuario,
                FechaCreacion = DateTime.Now
            };

            nuevoUsuario.Contrasena = _passwordHasher.HashPassword(nuevoUsuario, model.Contrasena);

            _context.Usuarios.Add(nuevoUsuario);
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Carrera entre el pre-check y el INSERT: el índice único de Email
                // es la última palabra. Si el email ya existe, es un duplicado de
                // negocio; cualquier otro fallo de base se propaga intacto.
                _context.Entry(nuevoUsuario).State = EntityState.Detached;
                if (await _context.Usuarios.AnyAsync(u => u.Email == model.Email, ct))
                    throw new EmailDuplicadoException(model.Email);
                throw;
            }
        }

        public async Task<UsuarioDto?> ObtenerUsuarioPorEmailAsync(string email, CancellationToken ct = default)
        {
            var emailNormalizado = NormalizarEmail(email);
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email == emailNormalizado, ct);
            if (usuario == null) return null;

            return Mapear(usuario);
        }

        public async Task<UsuarioDto?> ObtenerUsuarioPorIdAsync(int usuarioId, CancellationToken ct = default)
        {
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.UsuarioId == usuarioId, ct);
            if (usuario == null) return null;

            return Mapear(usuario);
        }

        private static UsuarioDto Mapear(Usuario usuario) => new()
        {
            UsuarioId = usuario.UsuarioId,
            Nombre = usuario.Nombre,
            Apellido = usuario.Apellido,
            Telefono = usuario.Telefono ?? string.Empty,
            Email = usuario.Email,
            Rol = usuario.Rol.ToString(),
            Activo = usuario.Activo,
            DosFactoresHabilitado = usuario.DosFactoresHabilitado
        };

    }
}
