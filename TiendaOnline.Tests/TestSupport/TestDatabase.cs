using Hangfire;
using Hangfire.InMemory;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Tests.TestSupport
{
    /// <summary>
    /// Contexto de EF para tests: igual que TiendaContext pero con un default de
    /// fecha compatible con SQLite (el default GETDATE() es T-SQL y rompe el
    /// CREATE TABLE del provider de SQLite; Fecha ya se setea en código siempre).
    /// </summary>
    public class TestTiendaContext : TiendaContext
    {
        public TestTiendaContext(DbContextOptions<TiendaContext> options, IUserSessionService userSession,
            IAuditoriaContexto? auditoriaContexto = null)
            : base(options, userSession, auditoriaContexto)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<MovimientoStock>()
                .Property(m => m.Fecha)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
        }
    }

    /// <summary>
    /// Database de test sobre SQLite in-memory con TiendaContext real.
    /// Se eligió SQLite (y no EF InMemory) porque el flujo de reserva de stock
    /// usa ExecuteUpdateAsync, que el provider InMemory no soporta.
    /// La conexión queda abierta mientras exista la instancia: un :memory: sin
    /// conexión viva se borra.
    /// </summary>
    public sealed class TestDatabase : IDisposable
    {
        private readonly SqliteConnection _connection;

        static TestDatabase()
        {
            // Los servicios encolan emails vía BackgroundJob (Hangfire estático).
            // Sin storage configurado tira "JobStorage.Current has not been initialized".
            JobStorage.Current = new InMemoryStorage();
        }

        public TestDatabase()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            using var context = CreateContext();
            context.Database.EnsureCreated();
        }

        /// <summary>
        /// Crea otro contexto sobre la MISMA database (misma conexión).
        /// Usalo para verificar estado: el change tracker de un contexto ya usado
        /// puede tener valores stale (ej. stock cambiado con ExecuteUpdateAsync).
        /// </summary>
        public TestTiendaContext CreateContext(int? userId = null, IAuditoriaContexto? auditoriaContexto = null)
        {
            var session = new Mock<IUserSessionService>();
            session.Setup(x => x.GetUserId()).Returns(userId);

            var options = new DbContextOptionsBuilder<TiendaContext>()
                .UseSqlite(_connection)
                .Options;

            return new TestTiendaContext(options, session.Object, auditoriaContexto);
        }

        /// <summary>Conexión viva compartida: los hosts de integración registran la DB sobre ella.</summary>
        public SqliteConnection Connection => _connection;

        public void Dispose()
        {
            _connection.Dispose();
        }

        // ------------------------------------------------------------------
        // Helpers de seed
        // ------------------------------------------------------------------

        public static Categoria SeedCategoria(TiendaContext ctx, string nombre = "Categoria Test", int? categoriaPadreId = null)
        {
            var categoria = new Categoria { Nombre = nombre, CategoriaPadreId = categoriaPadreId };
            ctx.Categorias.Add(categoria);
            ctx.SaveChanges();
            return categoria;
        }

        public static Usuario SeedUsuario(TiendaContext ctx, string? email = null, Rol rol = Rol.Usuario,
            string? telefono = null)
        {
            var usuario = new Usuario
            {
                Nombre = "Test",
                Apellido = "User",
                Email = email ?? $"user-{Guid.NewGuid():N}@test.local",
                Contrasena = "hash-fake",
                Rol = rol,
                Telefono = telefono
            };
            ctx.Usuarios.Add(usuario);
            ctx.SaveChanges();
            return usuario;
        }

        public static Producto SeedProducto(TiendaContext ctx, decimal precio = 100m, int stock = 5,
            string? nombre = null, int? categoriaId = null)
        {
            var categoria = categoriaId is int id
                ? ctx.Categorias.First(c => c.CategoriaId == id)
                : SeedCategoria(ctx);
            var producto = new Producto
            {
                Nombre = nombre ?? ("Prod-" + Guid.NewGuid().ToString("N")[..20]),
                Descripcion = "Producto de test",
                Precio = precio,
                Stock = stock,
                ImagenUrl = "https://img.test/producto.png",
                CategoriaId = categoria.CategoriaId
            };
            ctx.Productos.Add(producto);
            ctx.SaveChanges();
            return producto;
        }

        public static CaracteristicaCategoria SeedCaracteristicaCategoria(TiendaContext ctx, int categoriaId,
            string nombre = "Campo", int orden = 0)
        {
            var caracteristica = new CaracteristicaCategoria
            {
                CategoriaId = categoriaId,
                Nombre = nombre,
                Orden = orden
            };
            ctx.CaracteristicasCategoria.Add(caracteristica);
            ctx.SaveChanges();
            return caracteristica;
        }

        public static OfertaProducto SeedOferta(
            TiendaContext ctx,
            Producto producto,
            decimal precioOferta,
            DateTime? inicio = null,
            DateTime? fin = null,
            bool activa = true)
        {
            var oferta = new OfertaProducto
            {
                ProductoId = producto.ProductoId,
                PrecioOferta = precioOferta,
                FechaInicio = inicio ?? DateTime.Now.AddHours(-1),
                FechaFin = fin ?? DateTime.Now.AddDays(7),
                Activa = activa
            };
            ctx.OfertasProducto.Add(oferta);
            ctx.SaveChanges();
            return oferta;
        }

        public static ZonaEnvio SeedZonaEnvio(
            TiendaContext ctx,
            string provincia,
            decimal costo = 500m,
            bool activa = true)
        {
            var zona = new ZonaEnvio
            {
                Provincia = provincia,
                Costo = costo,
                Activa = activa
            };
            ctx.ZonasEnvio.Add(zona);
            ctx.SaveChanges();
            return zona;
        }

        public static AppSetting SeedAppSetting(
            TiendaContext ctx,
            string key,
            string? value = null,
            string group = "Envios")
        {
            var setting = new AppSetting
            {
                Key = key,
                Value = value,
                Group = group,
                IsSensitive = false,
                Description = "Setting de test",
                Type = "number"
            };
            ctx.AppSettings.Add(setting);
            ctx.SaveChanges();
            return setting;
        }

        public static Auditoria SeedAuditoria(
            TiendaContext ctx,
            Usuario? usuario = null,
            string accion = "Actualizó Pedido",
            string tablaAfectada = "Pedido",
            string entidadId = "1",
            DateTime? fecha = null,
            string datosAnteriores = "{}",
            string datosNuevos = "{}")
        {
            var auditoria = new Auditoria
            {
                UsuarioId = usuario?.UsuarioId,
                Accion = accion,
                TablaAfectada = tablaAfectada,
                EntidadId = entidadId,
                DatosAnteriores = datosAnteriores,
                DatosNuevos = datosNuevos,
                Fecha = fecha ?? DateTime.Now
            };
            ctx.Auditorias.Add(auditoria);
            ctx.SaveChanges();
            return auditoria;
        }

        public static Pedido SeedPedido(
            TiendaContext ctx,
            Usuario usuario,
            Producto producto,
            int cantidad,
            decimal? precioUnitario = null,
            EstadoPedido estado = EstadoPedido.Nuevo,
            EstadoPago estadoPago = EstadoPago.Pendiente,
            DateTime? fechaPedido = null,
            DateTime? fechaEnPreparacion = null,
            DateTime? fechaEnvio = null,
            DateTime? fechaEntrega = null,
            decimal costoEnvio = 0,
            string? transaccionId = null,
            MetodoPago metodoPago = MetodoPago.MercadoPago,
            string? comprobanteUrl = null,
            int? repartidorId = null,
            int? tarjetaRegaloId = null,
            decimal montoConTarjetaRegalo = 0)
        {
            var pedido = new Pedido
            {
                UsuarioId = usuario.UsuarioId,
                RepartidorId = repartidorId,
                MetodoPago = metodoPago,
                EsEnvioADomicilio = false,
                Estado = estado,
                EstadoPago = estadoPago,
                FechaPedido = fechaPedido ?? DateTime.Now,
                FechaEnPreparacion = fechaEnPreparacion ?? (estado == EstadoPedido.EnPreparacion ? DateTime.Now : null),
                FechaEnvio = fechaEnvio ?? (estado == EstadoPedido.Enviado ? DateTime.Now : null),
                FechaEntrega = fechaEntrega ?? (estado == EstadoPedido.Entregado ? DateTime.Now : null),
                FechaCancelado = estado == EstadoPedido.Cancelado ? DateTime.Now : null,
                CostoEnvio = costoEnvio,
                TransaccionPagoId = transaccionId,
                ComprobanteUrl = comprobanteUrl,
                TarjetaRegaloId = tarjetaRegaloId,
                MontoConTarjetaRegalo = montoConTarjetaRegalo
            };

            pedido.DetallesPedido.Add(new DetallePedido
            {
                ProductoId = producto.ProductoId,
                Cantidad = cantidad,
                PrecioUnitario = precioUnitario ?? producto.Precio,
                Producto = producto
            });

            ctx.Pedidos.Add(pedido);
            ctx.SaveChanges();
            return pedido;
        }

        public static MontoTarjetaRegalo SeedMontoTarjetaRegalo(
            TiendaContext ctx,
            decimal monto = 10000m,
            int orden = 0,
            bool activo = true)
        {
            var denominacion = new MontoTarjetaRegalo
            {
                Monto = monto,
                Orden = orden,
                Activo = activo
            };
            ctx.MontosTarjetaRegalo.Add(denominacion);
            ctx.SaveChanges();
            return denominacion;
        }

        public static CompraTarjetaRegalo SeedCompraTarjetaRegalo(
            TiendaContext ctx,
            Usuario usuario,
            decimal montoUnitario = 10000m,
            int cantidad = 1,
            MetodoPago metodoPago = MetodoPago.MercadoPago,
            EstadoCompraTarjetaRegalo estado = EstadoCompraTarjetaRegalo.Pendiente,
            DateTime? fechaCompra = null,
            string destinatarioNombre = "Destinatario",
            string destinatarioEmail = "destinatario@test.local",
            string? mensaje = null,
            string? comprobanteUrl = null)
        {
            var compra = new CompraTarjetaRegalo
            {
                UsuarioId = usuario.UsuarioId,
                MontoUnitario = montoUnitario,
                Cantidad = cantidad,
                Total = montoUnitario * cantidad,
                MetodoPago = metodoPago,
                Estado = estado,
                DestinatarioNombre = destinatarioNombre,
                DestinatarioEmail = destinatarioEmail,
                Mensaje = mensaje,
                FechaCompra = fechaCompra ?? DateTime.Now,
                ComprobanteUrl = comprobanteUrl,
                FechaComprobante = comprobanteUrl is null ? null : (fechaCompra ?? DateTime.Now)
            };
            ctx.ComprasTarjetaRegalo.Add(compra);
            ctx.SaveChanges();
            return compra;
        }

        public static TarjetaRegalo SeedTarjetaRegalo(
            TiendaContext ctx,
            decimal montoInicial = 10000m,
            decimal? saldo = null,
            EstadoTarjetaRegalo estado = EstadoTarjetaRegalo.Activa,
            OrigenTarjetaRegalo origen = OrigenTarjetaRegalo.Manual,
            Usuario? comprador = null,
            CompraTarjetaRegalo? compra = null,
            DateTime? fechaVencimiento = null,
            string destinatarioNombre = "Destinatario",
            string destinatarioEmail = "destinatario@test.local",
            string? mensaje = null,
            string? codigo = null,
            DateTime? fechaEmision = null)
        {
            var tarjeta = new TarjetaRegalo
            {
                Codigo = codigo ?? CodigoTarjetaRegalo.Generar(),
                MontoInicial = montoInicial,
                Saldo = saldo ?? montoInicial,
                Estado = estado,
                FechaEmision = fechaEmision ?? DateTime.Now,
                FechaVencimiento = fechaVencimiento,
                Origen = origen,
                CompradorUsuarioId = comprador?.UsuarioId,
                CompraTarjetaRegaloId = compra?.CompraTarjetaRegaloId,
                DestinatarioNombre = destinatarioNombre,
                DestinatarioEmail = destinatarioEmail,
                Mensaje = mensaje
            };
            ctx.TarjetasRegalo.Add(tarjeta);
            ctx.SaveChanges();
            return tarjeta;
        }

        public static ResenaProducto SeedResena(
            TiendaContext ctx,
            Usuario usuario,
            Producto producto,
            int puntuacion = 5,
            string? comentario = "Muy bueno",
            Pedido? pedido = null,
            DateTime? fechaCreacion = null)
        {
            var resena = new ResenaProducto
            {
                UsuarioId = usuario.UsuarioId,
                ProductoId = producto.ProductoId,
                PedidoId = pedido?.PedidoId,
                Puntuacion = puntuacion,
                Comentario = comentario,
                FechaCreacion = fechaCreacion ?? DateTime.Now
            };
            ctx.ResenasProducto.Add(resena);
            ctx.SaveChanges();
            return resena;
        }
    }
}
