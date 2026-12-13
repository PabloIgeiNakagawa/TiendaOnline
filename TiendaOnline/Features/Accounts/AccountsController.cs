using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using TiendaOnline.Application.Auth;
using TiendaOnline.Application.Carritos;
using TiendaOnline.Application.Seguridad;
using TiendaOnline.Application.Usuarios.Queries;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Enums;
using TiendaOnline.Features.Home;
using TiendaOnline.Features.Repartidor;
using TiendaOnline.Features.Usuarios.Admin;
using TiendaOnline.Features.Shared;

namespace TiendaOnline.Features.Accounts
{
    [Route("[controller]")]
    public class AccountsController : Controller
    {
        private readonly IAuthService _authService;
        private readonly IRecuperacionPasswordService _recuperacionService;
        private readonly IDosFactoresService _dosFactoresService;
        private readonly IRolQueryService _rolService;
        private readonly ICarritoSesionMigrador _migradorCarrito;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<AccountsController> _logger;

        public AccountsController(
            IAuthService authService,
            IRolQueryService rolQueryService,
            ILogger<AccountsController> logger,
            ICarritoSesionMigrador migradorCarrito,
            IRecuperacionPasswordService recuperacionService,
            IDosFactoresService dosFactoresService,
            IWebHostEnvironment environment)
        {
            _authService = authService;
            _rolService = rolQueryService;
            _logger = logger;
            _migradorCarrito = migradorCarrito;
            _recuperacionService = recuperacionService;
            _dosFactoresService = dosFactoresService;
            _environment = environment;
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> Register()
        {
            var model = new RegisterViewModel();

            if (User.IsInRole("Administrador"))
            {
                var roles = await _rolService.ObtenerTodosAsync(HttpContext.RequestAborted);
                model.RolesDisponibles = roles.Select(r => new SelectListItem
                {
                    Value = r.Id.ToString(),
                    Text = r.Nombre
                }).ToList();
            }
            else
            {
                model.RolesDisponibles = new List<SelectListItem>();
                model.RolId = (int)Rol.Usuario;
            }

            return View(model);
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("registro")]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid)
            {
                var roles = await _rolService.ObtenerTodosAsync(HttpContext.RequestAborted);
                model.RolesDisponibles = roles.Select(r => new SelectListItem
                {
                    Value = r.Id.ToString(),
                    Text = r.Nombre
                }).ToList();
                return View(model);
            }

            var esAdmin = User.IsInRole("Administrador");

            if (!esAdmin)
            {
                model.RolId = (int)Rol.Usuario;
            }

            var dto = new RegisterDto
            {
                Nombre = model.Nombre,
                Apellido = model.Apellido,
                Email = model.Email,
                Telefono = model.Telefono,
                FechaNacimiento = model.FechaNacimiento,
                Contrasena = model.Contrasena,
                RolId = model.RolId
            };

            await _authService.RegisterAsync(dto, permitirRolPersonalizado: esAdmin, HttpContext.RequestAborted);
            _logger.LogInformation("Usuario registrado: {Email} (rol {RolId})", dto.Email, dto.RolId);

            if (esAdmin)
            {
                TempData.SetMensajeExito("¡Usuario registrado!");
                return RedirectToAction(nameof(AdminUsuariosController.Listado), "AdminUsuarios");
            }
            else
            {
                TempData.SetMensajeExito("¡Te has registrado!");
                return RedirectToAction(nameof(Login));
            }
        }

        [HttpGet("[action]")]
        public IActionResult Login()
        {
            return View();
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            var usuarioDto = await _authService.ValidarCredencialesAsync(model.Email, model.Contrasena, HttpContext.RequestAborted);

            if (usuarioDto == null)
            {
                // El email intentado es la señal para detectar fuerza bruta / credential stuffing
                // (ValidarCredenciales no distingue email inexistente de contraseña incorrecta).
                _logger.LogWarning("Login fallido para {Email}", model.Email);
                ModelState.AddModelError("", "Email o contraseña incorrectas.");
                return View(model);
            }

            return await IniciarSesionAsync(usuarioDto);
        }

        // ------------------------------------------------------------------
        // Segundo factor del panel admin
        // ------------------------------------------------------------------

        [HttpGet("[action]")]
        public IActionResult DosFactores()
        {
            // Sin usuario pendiente no hay challenge que mostrar: volver al login
            // (el pendiente vive en session, nunca en un hidden del form).
            if (HttpContext.Session.GetInt32(SesionKeys.DosFactoresUsuarioId) is null)
                return RedirectToAction(nameof(Login));

            return View(new DosFactoresViewModel());
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("dos-factores")]
        public async Task<IActionResult> DosFactores(DosFactoresViewModel model)
        {
            var usuarioId = HttpContext.Session.GetInt32(SesionKeys.DosFactoresUsuarioId);
            if (usuarioId is null)
                return RedirectToAction(nameof(Login));

            if (!ModelState.IsValid)
                return View(model);

            var usuario = await _authService.ObtenerUsuarioPorIdAsync(usuarioId.Value, HttpContext.RequestAborted);
            if (usuario is null || !usuario.Activo)
            {
                HttpContext.Session.Remove(SesionKeys.DosFactoresUsuarioId);
                TempData.SetMensajeError("No pudimos completar el inicio de sesión. Probá de nuevo.");
                return RedirectToAction(nameof(Login));
            }

            var valido = await _dosFactoresService.ValidarCodigoAsync(
                usuario.UsuarioId, model.Codigo, HttpContext.RequestAborted);

            if (!valido)
            {
                _logger.LogWarning("Código 2FA inválido para el usuario {UsuarioId}", usuario.UsuarioId);
                ModelState.AddModelError(string.Empty, "El código no es válido o ya expiró.");
                return View(model);
            }

            HttpContext.Session.Remove(SesionKeys.DosFactoresUsuarioId);
            _logger.LogInformation("Segundo factor completado por el usuario {UsuarioId}", usuario.UsuarioId);
            return await CompletarInicioDeSesionAsync(usuario, cerrarCookieExterna: false);
        }

        [HttpGet("[action]")]
        public IActionResult OlvideMiPassword()
        {
            return View(new OlvideMiPasswordViewModel());
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("olvide-password")]
        public async Task<IActionResult> OlvideMiPassword(OlvideMiPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            await _recuperacionService.PedirResetPasswordAsync(model.Email, HttpContext.RequestAborted);

            // Respuesta genérica SIEMPRE (anti-enumeración): si el email no existe
            // el service no envió nada y el usuario ve el mismo mensaje que si
            // existiera — nunca se revela qué cuentas están registradas.
            TempData.SetMensajeExito("Si el email está registrado, te enviamos un enlace para recuperar tu contraseña. Revisá también la carpeta de spam.");
            return RedirectToAction(nameof(Login));
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> ResetPassword(string? token)
        {
            var valido = await _recuperacionService.ValidarTokenResetAsync(token ?? "", HttpContext.RequestAborted);
            if (valido is null)
            {
                // Enlace vencido, alterado o ya usado: salida amable al flujo para pedir otro.
                TempData.SetMensajeError("El enlace no es válido o ya expiró. Pedí uno nuevo.");
                return RedirectToAction(nameof(OlvideMiPassword));
            }

            return View(new ResetPasswordViewModel { Token = token! });
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("olvide-password")]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            var cambio = await _recuperacionService.ResetPasswordAsync(model.Token, model.Contrasena, HttpContext.RequestAborted);
            if (!cambio)
            {
                // El enlace murió mientras completaba el formulario (venció o alguien
                // ya lo usó): mensaje amable con salida al flujo de pedir otro.
                TempData.SetMensajeError("El enlace no es válido o ya expiró. Pedí uno nuevo.");
                return RedirectToAction(nameof(OlvideMiPassword));
            }

            TempData.SetMensajeExito("¡Listo! Tu contraseña fue actualizada. Iniciá sesión con la nueva.");
            return RedirectToAction(nameof(Login));
        }

        [HttpGet("[action]")]
        public IActionResult GoogleLogin()
        {
            var properties = new AuthenticationProperties { RedirectUri = Url.Action("GoogleResponse") };
            return Challenge(properties, GoogleDefaults.AuthenticationScheme);
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> GoogleResponse()
        {
            var result = await HttpContext.AuthenticateAsync("ExternalCookie");
            if (!result.Succeeded)
            {
                _logger.LogWarning("Login con Google falló durante la autenticación externa");
                TempData.SetMensajeError("Hubo un error al continuar con Google.");
                return RedirectToAction(nameof(Login));
            }

            var email = result.Principal.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrWhiteSpace(email))
            {
                _logger.LogWarning("Login con Google sin email en el principal");
                TempData.SetMensajeError("No pudimos iniciar sesión con Google. Intentá de nuevo.");
                return RedirectToAction(nameof(Login));
            }

            var usuarioDto = await _authService.ObtenerUsuarioPorEmailAsync(email, HttpContext.RequestAborted);

            if (usuarioDto == null)
            {
                var nombre = result.Principal.FindFirstValue(ClaimTypes.GivenName) ?? "Usuario";
                var apellido = result.Principal.FindFirstValue(ClaimTypes.Surname) ?? "";

                var nuevoUsuario = new RegisterDto
                {
                    Nombre = nombre,
                    Apellido = apellido,
                    Email = email,
                    RolId = (int)Rol.Usuario,
                    // La cuenta de Google no usa contraseña; el hash aleatorio evita
                    // una columna vacía si algún día se agrega login por password.
                    Contrasena = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
                };

                await _authService.RegisterAsync(nuevoUsuario, ct: HttpContext.RequestAborted);

                usuarioDto = await _authService.ObtenerUsuarioPorEmailAsync(email, HttpContext.RequestAborted);
            }

            // Defensa: si el re-fetch no devuelve nada (email vacío, carrera de datos),
            // cortamos acá con mensaje genérico en vez de tirar un NRE como 500.
            if (usuarioDto == null)
            {
                _logger.LogWarning("Login con Google: no se pudo resolver el usuario con email {Email}", email);
                TempData.SetMensajeError("No pudimos iniciar sesión con Google. Intentá de nuevo.");
                return RedirectToAction(nameof(Login));
            }

            // Usuario deshabilitado por el panel: no puede iniciar sesión ni con Google
            // (AuthService ya lo bloquea en Password; acá cubrimos la ruta OAuth)
            if (!usuarioDto.Activo)
            {
                _logger.LogWarning("Login con Google bloqueado: cuenta desactivada {Email}", email);
                TempData.SetMensajeError("Tu cuenta fue deshabilitada. Contactate con soporte.");
                return RedirectToAction(nameof(Login));
            }

            return await IniciarSesionAsync(usuarioDto, cerrarCookieExterna: true);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync("CookieAuth");
            return RedirectToAction(nameof(Login));
        }

        /// <summary>
        /// El final de ambos caminos de login (password y Google): si un admin
        /// tiene 2FA activo, acá se corta y sigue el challenge; si no, firma la
        /// cookie y redirige según el rol. Google cierra su cookie externa en el
        /// branch del challenge para no dejarla viva mientras se espera el código.
        /// </summary>
        private async Task<IActionResult> IniciarSesionAsync(UsuarioDto usuarioDto, bool cerrarCookieExterna = false)
        {
            if (RequiereSegundoFactor(usuarioDto))
            {
                if (cerrarCookieExterna)
                    await HttpContext.SignOutAsync("ExternalCookie");

                HttpContext.Session.SetInt32(SesionKeys.DosFactoresUsuarioId, usuarioDto.UsuarioId);
                return RedirectToAction(nameof(DosFactores));
            }

            return await CompletarInicioDeSesionAsync(usuarioDto, cerrarCookieExterna);
        }

        // En Development el 2FA no se pide (el panel tiene que ser usable sin el
        // teléfono a mano); Testing y Production exigen el challenge.
        private bool RequiereSegundoFactor(UsuarioDto usuarioDto)
            => !_environment.IsDevelopment()
               && usuarioDto.DosFactoresHabilitado
               && usuarioDto.Rol == Rol.Administrador.ToString();

        private async Task<IActionResult> CompletarInicioDeSesionAsync(UsuarioDto usuarioDto, bool cerrarCookieExterna)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, usuarioDto.UsuarioId.ToString()),
                new Claim(ClaimTypes.Name, usuarioDto.Nombre),
                new Claim(ClaimTypes.Surname, usuarioDto.Apellido),
                // Un usuario puede no tener teléfono (lo de Google, o el reset de
                // contraseña de una cuenta sin teléfono): el claim con null explota.
                new Claim(ClaimTypes.MobilePhone, usuarioDto.Telefono ?? ""),
                new Claim(ClaimTypes.Email, usuarioDto.Email),
                new Claim(ClaimTypes.Role, usuarioDto.Rol)
            };

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "CookieAuth"));

            // Cerrar cualquier cookie de autenticación previa antes de firmar la
            // nueva: dos caminos (password y Google) terminan acá y ninguno debe
            // dejar viva la sesión anterior.
            await HttpContext.SignOutAsync("CookieAuth");
            await HttpContext.SignInAsync("CookieAuth", principal, new AuthenticationProperties
            {
                IsPersistent = true
            });

            // Google deja una cookie temporal (ExternalCookie) que conviene cerrar.
            if (cerrarCookieExterna)
                await HttpContext.SignOutAsync("ExternalCookie");

            await FusionarCarritoDeSesionAsync(usuarioDto.UsuarioId);

            return RedirigirSegunRol(usuarioDto.Rol);
        }

        private IActionResult RedirigirSegunRol(string rol)
        {
            if (rol == "Administrador")
                return RedirectToAction(nameof(HomeController.IndexAdmin), "Home");

            // El personal de reparto va a su cola: la tienda es el destino del cliente.
            if (rol == "Repartidor")
                return RedirectToAction(nameof(RepartidorController.Index), "Repartidor");

            return RedirectToAction(nameof(HomeController.Index), "Home");
        }

        /// <summary>
        /// El carrito que el anónimo venía armando en la sesión pasa a su carrito
        /// guardado en BD. Un fallo acá no puede romper el login: si algo sale mal
        /// solo queda el carrito persistido que ya tenía la cuenta.
        /// </summary>
        private async Task FusionarCarritoDeSesionAsync(int usuarioId)
        {
            try
            {
                if (await _migradorCarrito.FusionarConCarritoGuardadoAsync(usuarioId))
                {
                    TempData.SetMensajeExito("¡Bienvenido! Sumamos al carrito guardado los productos que venías armando.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo fusionar el carrito de sesión para el usuario {UsuarioId}", usuarioId);
            }
        }
    }
}
