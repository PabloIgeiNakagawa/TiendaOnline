using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Application.Common.Interfaces;

namespace TiendaOnline.Infrastructure.Persistence
{
    public class TiendaContext : DbContext
    {
        // Largo de las columnas de contexto de auditoría: la config de tabla y el
        // recorte defensivo del valor viven juntos (un User-Agent más largo que la
        // columna tumbaría el save completo del cambio de negocio).
        public const int LargoMaximoIp = 45;
        public const int LargoMaximoUserAgent = 512;
        public const int LargoMaximoCorrelationId = 64;

        private readonly IUserSessionService _userSession;
        private readonly IAuditoriaContexto? _auditoriaContexto;

        public TiendaContext(
            DbContextOptions<TiendaContext> options,
            IUserSessionService userSession,
            IAuditoriaContexto? auditoriaContexto = null)
            : base(options)
        {
            _userSession = userSession;
            _auditoriaContexto = auditoriaContexto;
        }

        // Columnas que jamás viajan al JSON de auditoría: un hash de contraseña no es un dato de negocio.
        private static readonly HashSet<string> PropiedadesExcluidas = new(StringComparer.Ordinal)
        {
            nameof(Usuario.Contrasena),
            nameof(Usuario.TotpSecret),
            // El código de la gift card es material de canje: la auditoría guarda
            // la tarjeta por id, nunca el código completo.
            nameof(TarjetaRegalo.Codigo)
        };

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            // Captura ANTES del primer save: OriginalValues se pierden cuando la entidad pasa a Unchanged
            // y las entidades Added recién entonces reciben su id real.
            var auditoriasPendientes = CapturarAuditorias();
            if (auditoriasPendientes.Count == 0)
            {
                return await base.SaveChangesAsync(cancellationToken);
            }

            // Negocio y auditoría comparten commit: si la inserción de auditoría falla,
            // el cambio de negocio también se revierte (no quedan cambios sin registro).
            // Si el caller ya abrió transacción (pedidos, stock), la auditoría se suma a la misma.
            var transaccionPropia = Database.CurrentTransaction is null;
            var transaccion = transaccionPropia ? await Database.BeginTransactionAsync(cancellationToken) : null;

            try
            {
                var resultado = await base.SaveChangesAsync(cancellationToken);

                foreach (var (entry, auditoria) in auditoriasPendientes)
                {
                    // Solo las altas dependen del save: recién ahí la DB asigna el id real.
                    // Las bajas ya se completaron al capturar (tras el save su fila queda Detached).
                    if (auditoria.DatosNuevos is null)
                    {
                        auditoria.EntidadId = entry.Properties
                            .First(p => p.Metadata.IsPrimaryKey())
                            .CurrentValue?.ToString() ?? "0";
                        auditoria.DatosNuevos = Serializar(entry, valoresActuales: true, soloModificadas: false);
                    }

                    Auditorias.Add(auditoria);
                }

                await base.SaveChangesAsync(cancellationToken);

                if (transaccionPropia && transaccion != null)
                {
                    await transaccion.CommitAsync(cancellationToken);
                }

                return resultado;
            }
            catch
            {
                if (transaccionPropia && transaccion != null)
                {
                    await transaccion.RollbackAsync(cancellationToken);
                }
                throw;
            }
            finally
            {
                if (transaccion != null)
                {
                    await transaccion.DisposeAsync();
                }
            }
        }

        private List<(EntityEntry Entry, Auditoria Auditoria)> CapturarAuditorias()
        {
            var usuarioId = _userSession.GetUserId();
            var pendientes = new List<(EntityEntry, Auditoria)>();

            foreach (var entry in ChangeTracker.Entries())
            {
                // La propia tabla de auditoría no se audita (recursión infinita);
                // un Modified sin columnas marcadas es ruido de fix-up de navegaciones, no un cambio real.
                // El carrito del usuario se toca en cada interacción y refresh de vista
                // (agregar/quitar/refrescar precios): auditarlo es ruido sin valor de negocio.
                // La ubicación del repartidor se actualiza con cada latido del GPS:
                // mismo caso, dato efímero sin valor de auditoría. Los favoritos se
                // togglean desde el catálogo en cada visita: ruido, no un cambio de negocio.
                // El outbox es una cola de mensajes: su alta y su marca de publicado
                // las escribe el sistema, no un cambio de negocio que auditar.
                if (entry.Entity is Auditoria or CarritoUsuario or UbicacionRepartidor or FavoritoUsuario or CodigoRecuperacion or EventoOutbox ||
                    entry.State is EntityState.Detached or EntityState.Unchanged)
                    continue;
                // Un Modified cuyas únicas columnas tocadas están excluidas (el hash de
                // contraseña) no tiene datos auditables: el evento de negocio se registra
                // explícito, no como un update vacío. También cubre el fix-up de navegaciones.
                if (entry.State == EntityState.Modified &&
                    !entry.Properties.Any(p => p.IsModified && !PropiedadesExcluidas.Contains(p.Metadata.Name)))
                    continue;

                var nombreTabla = entry.Entity.GetType().Name;
                var accionBase = entry.State switch
                {
                    EntityState.Added => $"Creó {nombreTabla}",
                    EntityState.Deleted => $"Eliminó {nombreTabla}",
                    _ => $"Actualizó {nombreTabla}"
                };

                var esAlta = entry.State == EntityState.Added;
                var esBaja = entry.State == EntityState.Deleted;
                // Solo los updates muestran delta de columnas; altas y bajas describen la fila entera.
                var soloModificadas = entry.State == EntityState.Modified;

                string? datosNuevos;
                string? entidadId;
                if (esAlta)
                {
                    // El id real lo asigna la DB en el save: DatosNuevos y EntidadId se completan después.
                    datosNuevos = null;
                    entidadId = null;
                }
                else
                {
                    datosNuevos = esBaja ? "{}" : Serializar(entry, valoresActuales: true, soloModificadas);
                    entidadId = entry.Properties
                        .First(p => p.Metadata.IsPrimaryKey())
                        .CurrentValue?.ToString() ?? "0";
                }

                pendientes.Add((entry, CrearAuditoria(usuarioId, nombreTabla, accionBase, entry,
                    esAlta: esAlta, soloModificadas: soloModificadas,
                    datosNuevos: datosNuevos, entidadId: entidadId)));
            }

            return pendientes;
        }

        private Auditoria CrearAuditoria(
            int? usuarioId,
            string nombreTabla,
            string accionBase,
            EntityEntry entry,
            bool esAlta,
            bool soloModificadas,
            string? datosNuevos,
            string? entidadId)
        {
            var auditoria = new Auditoria
            {
                UsuarioId = usuarioId,
                TablaAfectada = nombreTabla,
                // Sin usuario de sesión (jobs de Hangfire, webhooks): la acción queda marcada Sistema.
                Accion = usuarioId is null ? $"Sistema: {accionBase}" : accionBase,
                Fecha = DateTime.Now,
                DatosAnteriores = esAlta ? "{}" : Serializar(entry, valoresActuales: false, soloModificadas),
                // En altas quedan null acá y se llenan después del primer save, cuando ya existe el id.
                DatosNuevos = datosNuevos!,
                EntidadId = entidadId!
            };
            CompletarContexto(auditoria);
            return auditoria;
        }

        /// <summary>
        /// Completa el contexto del request en una fila de auditoría (captura automática
        /// y writer explícito). Los valores se recortan al largo de su columna.
        /// </summary>
        internal void CompletarContexto(Auditoria auditoria)
        {
            auditoria.Ip = Recortar(_auditoriaContexto?.Ip, LargoMaximoIp);
            auditoria.UserAgent = Recortar(_auditoriaContexto?.UserAgent, LargoMaximoUserAgent);
            auditoria.CorrelationId = Recortar(_auditoriaContexto?.CorrelationId, LargoMaximoCorrelationId);
            auditoria.Origen = _auditoriaContexto?.Origen ?? "Sistema";
        }

        private static string? Recortar(string? valor, int largoMaximo)
            => valor is null || valor.Length <= largoMaximo ? valor : valor[..largoMaximo];

        // Updates: solo las columnas que EF marcó como modificadas; altas y bajas: fila completa.
        private static string Serializar(EntityEntry entry, bool valoresActuales, bool soloModificadas)
        {
            var propiedades = new Dictionary<string, object?>(StringComparer.Ordinal);

            foreach (var propiedad in entry.Properties)
            {
                if (PropiedadesExcluidas.Contains(propiedad.Metadata.Name))
                    continue;
                if (soloModificadas && !propiedad.IsModified)
                    continue;

                propiedades[propiedad.Metadata.Name] = valoresActuales
                    ? propiedad.CurrentValue
                    : propiedad.OriginalValue;
            }

            // Enums legibles en la auditoría: "Estado": "EnPreparacion" en el JSON,
            // misma regla que las columnas de estados desde EstadosEnTexto.
            return AuditoriaJson.Serializar(propiedades);
        }

        public DbSet<Auditoria> Auditorias { get; set; }
        public DbSet<Usuario> Usuarios { get; set; }
        public DbSet<Direccion> Direcciones { get; set; }
        public DbSet<Producto> Productos { get; set; }
        public DbSet<Pedido> Pedidos { get; set; }
        public DbSet<DetallePedido> DetallesPedido { get; set; }
        public DbSet<Categoria> Categorias { get; set; }
        public DbSet<MovimientoStock> MovimientosStock { get; set; }
        public DbSet<OfertaProducto> OfertasProducto { get; set; }
        public DbSet<ZonaEnvio> ZonasEnvio { get; set; }
        public DbSet<AppSetting> AppSettings { get; set; }
        public DbSet<CarritoUsuario> CarritosUsuarios { get; set; }
        public DbSet<ProductoImagen> ImagenesProducto { get; set; }
        public DbSet<CaracteristicaCategoria> CaracteristicasCategoria { get; set; }
        public DbSet<CaracteristicaProducto> CaracteristicasProducto { get; set; }
        public DbSet<UbicacionRepartidor> UbicacionesRepartidor { get; set; }
        public DbSet<FavoritoUsuario> FavoritosUsuarios { get; set; }
        public DbSet<ResenaProducto> ResenasProducto { get; set; }
        public DbSet<CodigoRecuperacion> CodigosRecuperacion { get; set; }
        public DbSet<EventoOutbox> EventosOutbox { get; set; }
        public DbSet<MontoTarjetaRegalo> MontosTarjetaRegalo { get; set; }
        public DbSet<TarjetaRegalo> TarjetasRegalo { get; set; }
        public DbSet<MovimientoTarjetaRegalo> MovimientosTarjetaRegalo { get; set; }
        public DbSet<CompraTarjetaRegalo> ComprasTarjetaRegalo { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Direccion>(entity =>
            {
                entity.HasOne(d => d.Usuario)
                      .WithMany(u => u.Direcciones)
                      .HasForeignKey(d => d.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade); // Si borro un usuario, mueren sus direcciones
            });

            modelBuilder.Entity<Usuario>()
                .HasIndex(u => u.Email)
                .IsUnique();

            modelBuilder.Entity<Categoria>()
                .HasOne(c => c.CategoriaPadre)
                .WithMany(c => c.Subcategorias)
                .HasForeignKey(c => c.CategoriaPadreId)
                .OnDelete(DeleteBehavior.Restrict);

            // La FK Producto→Categoría es obligatoria y con Restrict: borrar físicamente
            // una categoría no puede arrastrar sus productos (la convención de EF la
            // dejaba en Cascade). Las bajas comerciales son lógicas (Activo/Activa);
            // Restrict queda como guard de última línea en la base.
            modelBuilder.Entity<Producto>()
                .HasOne(p => p.Categoria)
                .WithMany(c => c.Productos)
                .HasForeignKey(p => p.CategoriaId)
                .OnDelete(DeleteBehavior.Restrict);

            // Precisión decimal del dinero en un solo lugar (el fluent): el Domain
            // queda sin atributos propios de EF.
            modelBuilder.Entity<Producto>()
                .Property(p => p.Precio)
                .HasPrecision(18, 2);

            modelBuilder.Entity<DetallePedido>()
                .Property(d => d.PrecioUnitario)
                .HasPrecision(18, 2);

            // Galería del visor: imágenes adicionales del producto. Hijo dueño del
            // producto (muere con él); la principal vive en Producto.ImagenUrl y
            // acá solo están las extras, en el orden de subida.
            modelBuilder.Entity<ProductoImagen>(entity =>
            {
                entity.HasOne(i => i.Producto)
                      .WithMany(p => p.Imagenes)
                      .HasForeignKey(i => i.ProductoId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(i => i.ProductoId);
            });

            // Ficha técnica: el campo lo define la categoría dueña (un nombre por
            // categoría, ordenado para la tabla pública). Hijo de configuración:
            // muere con la categoría.
            modelBuilder.Entity<CaracteristicaCategoria>(entity =>
            {
                entity.ToTable("CaracteristicasCategoria");

                entity.Property(c => c.Nombre)
                      .HasMaxLength(100)
                      .IsRequired();

                entity.HasOne(c => c.Categoria)
                      .WithMany(cat => cat.Caracteristicas)
                      .HasForeignKey(c => c.CategoriaId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(c => new { c.CategoriaId, c.Nombre })
                      .IsUnique();
            });

            // Valor del campo en un producto: una fila por (producto, campo).
            // Muere con el producto o con la definición del campo; el nombre del
            // campo nunca se copia acá (la ficha se arma por join).
            modelBuilder.Entity<CaracteristicaProducto>(entity =>
            {
                entity.ToTable("CaracteristicasProducto");

                entity.Property(c => c.Valor)
                      .HasMaxLength(200)
                      .IsRequired();

                entity.HasOne(c => c.Producto)
                      .WithMany(p => p.Caracteristicas)
                      .HasForeignKey(c => c.ProductoId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(c => c.CaracteristicaCategoria)
                      .WithMany(cc => cc.Valores)
                      .HasForeignKey(c => c.CaracteristicaCategoriaId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(c => new { c.ProductoId, c.CaracteristicaCategoriaId })
                      .IsUnique();
            });

            // Favoritos: una fila por (usuario, producto). Hijo de ambos lados:
            // se va con el usuario o con el producto. El índice único evita
            // duplicados aunque dos pestañas toggleén a la vez.
            modelBuilder.Entity<FavoritoUsuario>(entity =>
            {
                entity.ToTable("FavoritosUsuarios");

                entity.HasOne(f => f.Usuario)
                      .WithMany(u => u.Favoritos)
                      .HasForeignKey(f => f.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(f => f.Producto)
                      .WithMany(p => p.Favoritos)
                      .HasForeignKey(f => f.ProductoId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(f => new { f.UsuarioId, f.ProductoId })
                      .IsUnique();

                entity.HasIndex(f => f.ProductoId);
            });

            // Reseñas de producto: una fila por (usuario, producto). Hijo del
            // usuario y del producto (se va con cualquiera de los dos, como el
            // favorito); el pedido que la habilitó es contexto opcional (SetNull).
            modelBuilder.Entity<ResenaProducto>(entity =>
            {
                entity.ToTable("ResenasProducto");

                entity.Property(r => r.Comentario)
                      .HasMaxLength(1000);

                entity.HasOne(r => r.Usuario)
                      .WithMany(u => u.Resenas)
                      .HasForeignKey(r => r.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.Producto)
                      .WithMany(p => p.Resenas)
                      .HasForeignKey(r => r.ProductoId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.Pedido)
                      .WithMany()
                      .HasForeignKey(r => r.PedidoId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(r => new { r.UsuarioId, r.ProductoId })
                      .IsUnique();

                entity.HasIndex(r => r.ProductoId);
            });

            // Códigos de recuperación del 2FA: material de seguridad, hijo del
            // usuario; se va con él y no se audita (igual que el secreto TOTP).
            modelBuilder.Entity<CodigoRecuperacion>(entity =>
            {
                entity.ToTable("CodigosRecuperacion");

                entity.HasOne(c => c.Usuario)
                      .WithMany(u => u.CodigosRecuperacion)
                      .HasForeignKey(c => c.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.Property(c => c.CodigoHash)
                      .HasMaxLength(64)
                      .IsRequired();

                entity.HasIndex(c => c.UsuarioId);
            });

            modelBuilder.Entity<MovimientoStock>(entity =>
            {
                entity.Property(m => m.Tipo)
                    .HasConversion<string>()
                    .HasMaxLength(30)
                    .IsRequired();

                entity.Property(m => m.Fecha)
                    .HasDefaultValueSql("GETDATE()"); // El servidor pone la fecha

                entity.HasOne(m => m.Producto)
                    .WithMany(p => p.Movimientos)
                    .HasForeignKey(m => m.ProductoId)
                    .OnDelete(DeleteBehavior.Restrict); // El historial de stock sobrevive a la baja del producto (trazabilidad, como DetallePedido.Producto)

                entity.HasOne(m => m.Pedido)
                    .WithMany(p => p.Movimientos)
                    .HasForeignKey(m => m.PedidoId)
                    .OnDelete(DeleteBehavior.SetNull); // Si se borra el pedido, el movimiento queda como historial

                entity.HasIndex(m => m.ProductoId);
                entity.HasIndex(m => m.Fecha);
            });

            modelBuilder.Entity<Pedido>(entity =>
            {
                entity.ToTable("Pedidos");

                // Estados del negocio como texto: la base se lee a ojo
                // ('EnPreparacion', no 1). Misma regla que MovimientoStock.Tipo.
                entity.Property(p => p.Estado)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(p => p.EstadoPago)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                // El método de pago viaja como texto: el enum MetodoPago es la única
                // fuente de verdad (la tabla MetodoDePago se retiró con la migration
                // MetodoPagoComoTexto).
                entity.Property(p => p.MetodoPago)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.HasOne(p => p.Usuario)
                      .WithMany(u => u.Pedidos)
                      .HasForeignKey(p => p.UsuarioId)
                      .OnDelete(DeleteBehavior.Restrict); // Si borro un usuario, NO se borran sus pedidos

                // Quien entrega el pedido es un usuario con rol Repartidor. Restrict:
                // dar de baja un repartidor no puede arrastrar el historial de pedidos.
                entity.HasOne(p => p.Repartidor)
                      .WithMany()
                      .HasForeignKey(p => p.RepartidorId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(p => p.RepartidorId);

                entity.Property(p => p.CostoEnvio)
                      .HasPrecision(18, 2);
            });

            // Rol del usuario: también texto, regla única para los estados del negocio.
            modelBuilder.Entity<Usuario>(entity =>
            {
                entity.Property(u => u.Rol)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(u => u.FechaNacimiento)
                      .HasColumnType("date");
            });

            modelBuilder.Entity<DetallePedido>(entity =>
            {
                entity.HasOne(dp => dp.Pedido)
                    .WithMany(p => p.DetallesPedido)
                    .HasForeignKey(dp => dp.PedidoId)
                    .OnDelete(DeleteBehavior.Cascade); // Si borras el pedido, se borran sus líneas

                entity.HasOne(dp => dp.Producto)
                    .WithMany()
                    .HasForeignKey(dp => dp.ProductoId)
                    .OnDelete(DeleteBehavior.Restrict); // No se borra un producto que está en un pedido
            });

            modelBuilder.Entity<OfertaProducto>(entity =>
            {
                entity.ToTable("OfertaProducto");

                entity.Property(e => e.PrecioOferta)
                      .HasPrecision(18, 2);

                entity.HasOne(d => d.Producto)
                      .WithMany(p => p.Ofertas)
                      .HasForeignKey(d => d.ProductoId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            // Configuración de ZonaEnvio: una tarifa por provincia (el seed la completa con las 24).
            modelBuilder.Entity<ZonaEnvio>(entity =>
            {
                entity.ToTable("ZonasEnvio");

                entity.Property(z => z.Costo)
                      .HasPrecision(18, 2);

                entity.HasIndex(z => z.Provincia)
                      .IsUnique();
            });

            // Carrito persistido: una fila por usuario (snapshot JSON como session).
            // El PK es el UsuarioId: no hay identidad porque el usuario ya existe.
            modelBuilder.Entity<CarritoUsuario>(entity =>
            {
                entity.ToTable("CarritosUsuarios");

                entity.Property(c => c.UsuarioId)
                      .ValueGeneratedNever();

                entity.HasOne<Usuario>()
                      .WithOne()
                      .HasForeignKey<CarritoUsuario>(c => c.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade); // Sin dueño, el carrito guardado sobra
            });

            // Última posición del repartidor: una fila por usuario (misma forma
            // que el carrito), sin historial. La fila se pisa en cada latido y
            // muere cuando el repartidor deja de compartir o no le quedan entregas.
            modelBuilder.Entity<UbicacionRepartidor>(entity =>
            {
                entity.ToTable("UbicacionesRepartidor");

                entity.Property(u => u.UsuarioId)
                      .ValueGeneratedNever();

                entity.HasOne(u => u.Usuario)
                      .WithOne()
                      .HasForeignKey<UbicacionRepartidor>(u => u.UsuarioId)
                      .OnDelete(DeleteBehavior.Cascade); // Sin dueño, la última posición es dato muerto
            });

            // Auditoría: columnas acotadas e índices para el panel (fecha) y el
            // historial de una entidad puntual (tabla + id).
            modelBuilder.Entity<Auditoria>(entity =>
            {
                entity.Property(a => a.Accion)
                      .HasMaxLength(200)
                      .IsRequired();

                entity.Property(a => a.TablaAfectada)
                      .HasMaxLength(100)
                      .IsRequired();

                entity.Property(a => a.EntidadId)
                      .HasMaxLength(100)
                      .IsRequired();

                entity.Property(a => a.Ip).HasMaxLength(LargoMaximoIp);
                entity.Property(a => a.UserAgent).HasMaxLength(LargoMaximoUserAgent);
                entity.Property(a => a.CorrelationId).HasMaxLength(LargoMaximoCorrelationId);
                entity.Property(a => a.Origen).HasMaxLength(50);

                entity.HasIndex(a => a.Fecha);
                entity.HasIndex(a => new { a.TablaAfectada, a.EntidadId });
            });

            // Outbox hacia Tesorería: el EventoId es la clave idempotente del
            // consumidor (única también acá: un evento no se encola dos veces con
            // el mismo id). El índice por PublicadoEn cubre el barrido del job.
            modelBuilder.Entity<EventoOutbox>(entity =>
            {
                entity.ToTable("EventosOutbox");

                entity.Property(e => e.Tipo)
                      .HasMaxLength(EventoOutbox.LargoMaximoTipo)
                      .IsRequired();

                entity.Property(e => e.Payload)
                      .IsRequired();

                entity.Property(e => e.UltimoError)
                      .HasMaxLength(EventoOutbox.LargoMaximoError);

                entity.HasIndex(e => e.EventoId)
                      .IsUnique();

                entity.HasIndex(e => e.PublicadoEn);
            });

            // Tarjetas de regalo: catálogo de montos, tarjetas emitidas y su
            // historial de saldo. El código es único y no se audita; los estados
            // viajan como texto (misma regla que Pedido/Usuario).
            modelBuilder.Entity<MontoTarjetaRegalo>(entity =>
            {
                entity.ToTable("MontosTarjetaRegalo");

                entity.Property(m => m.Monto)
                      .HasPrecision(18, 2);

                entity.HasIndex(m => m.Monto)
                      .IsUnique();
            });

            modelBuilder.Entity<CompraTarjetaRegalo>(entity =>
            {
                entity.ToTable("ComprasTarjetaRegalo");

                entity.Property(c => c.MontoUnitario).HasPrecision(18, 2);
                entity.Property(c => c.Total).HasPrecision(18, 2);

                entity.Property(c => c.MetodoPago)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(c => c.Estado)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.HasOne(c => c.Usuario)
                      .WithMany(u => u.ComprasTarjetasRegalo)
                      .HasForeignKey(c => c.UsuarioId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(c => c.Estado);
                entity.HasIndex(c => c.FechaCompra);
                entity.HasIndex(c => c.TransaccionPagoId);
            });

            modelBuilder.Entity<TarjetaRegalo>(entity =>
            {
                entity.ToTable("TarjetasRegalo");

                entity.Property(t => t.Codigo)
                      .HasMaxLength(19)
                      .IsRequired();

                entity.HasIndex(t => t.Codigo)
                      .IsUnique();

                entity.Property(t => t.MontoInicial).HasPrecision(18, 2);
                entity.Property(t => t.Saldo).HasPrecision(18, 2);

                entity.Property(t => t.Estado)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(t => t.Origen)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.HasOne(t => t.CompradorUsuario)
                      .WithMany(u => u.TarjetasRegaloCompradas)
                      .HasForeignKey(t => t.CompradorUsuarioId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(t => t.Compra)
                      .WithMany(c => c.Tarjetas)
                      .HasForeignKey(t => t.CompraTarjetaRegaloId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(t => t.DestinatarioEmail);
                entity.HasIndex(t => t.Estado);
            });

            modelBuilder.Entity<MovimientoTarjetaRegalo>(entity =>
            {
                entity.ToTable("MovimientosTarjetaRegalo");

                entity.Property(m => m.Tipo)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(m => m.Monto).HasPrecision(18, 2);
                entity.Property(m => m.SaldoResultante).HasPrecision(18, 2);

                entity.HasOne(m => m.TarjetaRegalo)
                      .WithMany(t => t.Movimientos)
                      .HasForeignKey(m => m.TarjetaRegaloId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(m => m.Pedido)
                      .WithMany()
                      .HasForeignKey(m => m.PedidoId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(m => m.TarjetaRegaloId);
                entity.HasIndex(m => m.PedidoId);
                entity.HasIndex(m => m.Fecha);
            });

            // El pedido recuerda qué tarjeta aplicó y por cuánto: la reversión de
            // una cancelación/vencimiento se apoya en ese snapshot.
            modelBuilder.Entity<Pedido>(entity =>
            {
                entity.HasOne(p => p.TarjetaRegalo)
                      .WithMany()
                      .HasForeignKey(p => p.TarjetaRegaloId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.Property(p => p.MontoConTarjetaRegalo)
                      .HasPrecision(18, 2);

                entity.HasIndex(p => p.TarjetaRegaloId);
            });

            base.OnModelCreating(modelBuilder);
        }
    }
}
