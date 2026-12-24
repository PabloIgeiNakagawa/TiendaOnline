using Microsoft.EntityFrameworkCore;
using Tesoreria.Domain.Entities;

namespace Tesoreria.Infrastructure.Persistence
{
    /// <summary>
    /// Base propia de Tesorería: no comparte tablas ni conexión con la tienda.
    /// La config de dinero y de columnas vive acá (el Domain queda POCO).
    /// </summary>
    public class TesoreriaContext : DbContext
    {
        public TesoreriaContext(DbContextOptions<TesoreriaContext> options) : base(options) { }

        public DbSet<Cuenta> Cuentas { get; set; }
        public DbSet<Asiento> Asientos { get; set; }
        public DbSet<LineaAsiento> LineasAsiento { get; set; }
        public DbSet<PagoRegistrado> PagosRegistrados { get; set; }
        public DbSet<EventoProcesado> EventosProcesados { get; set; }
        public DbSet<ImportacionConciliacion> ImportacionesConciliacion { get; set; }
        public DbSet<MovimientoExterno> MovimientosExternos { get; set; }
        public DbSet<TarjetaRegaloContabilizada> TarjetasRegaloContabilizadas { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Cuenta>(entity =>
            {
                entity.ToTable("Cuentas");

                entity.Property(c => c.Codigo)
                      .HasMaxLength(20)
                      .IsRequired();

                entity.Property(c => c.Nombre)
                      .HasMaxLength(100)
                      .IsRequired();

                // Los enums del dominio se guardan como texto: la base se lee a ojo.
                entity.Property(c => c.Tipo)
                      .HasConversion<string>()
                      .HasMaxLength(20)
                      .IsRequired();

                entity.HasIndex(c => c.Codigo)
                      .IsUnique();
            });

            modelBuilder.Entity<Asiento>(entity =>
            {
                entity.ToTable("Asientos");

                entity.Property(a => a.Descripcion)
                      .HasMaxLength(200)
                      .IsRequired();

                entity.Property(a => a.Origen)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(a => a.ReferenciaExterna)
                      .HasMaxLength(100);

                entity.Property(a => a.CreadoPor)
                      .HasMaxLength(100);

                entity.HasIndex(a => a.Fecha);
                entity.HasIndex(a => a.EventoId);
            });

            modelBuilder.Entity<LineaAsiento>(entity =>
            {
                entity.ToTable("LineasAsiento");

                entity.Property(l => l.Debe).HasPrecision(18, 2);
                entity.Property(l => l.Haber).HasPrecision(18, 2);

                // Las líneas mueren con su asiento; una cuenta con historia no
                // se borra (Restrict): se desactiva.
                entity.HasOne(l => l.Asiento)
                      .WithMany(a => a.Lineas)
                      .HasForeignKey(l => l.AsientoId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(l => l.Cuenta)
                      .WithMany(c => c.Lineas)
                      .HasForeignKey(l => l.CuentaId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(l => l.CuentaId);
            });

            modelBuilder.Entity<PagoRegistrado>(entity =>
            {
                entity.ToTable("PagosRegistrados");

                entity.Property(p => p.MetodoPago)
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(p => p.Estado)
                      .HasConversion<string>()
                      .HasMaxLength(20)
                      .IsRequired();

                entity.Property(p => p.Monto).HasPrecision(18, 2);
                entity.Property(p => p.Subtotal).HasPrecision(18, 2);
                entity.Property(p => p.CostoEnvio).HasPrecision(18, 2);
                entity.Property(p => p.MontoConTarjetaRegalo).HasPrecision(18, 2);

                entity.Property(p => p.TransaccionPagoId)
                      .HasMaxLength(100);

                // Un pago por pedido y por evento: la proyección no duplica plata.
                entity.HasIndex(p => p.PedidoId).IsUnique();
                entity.HasIndex(p => p.EventoId).IsUnique();

                entity.HasOne(p => p.Asiento)
                      .WithMany()
                      .HasForeignKey(p => p.AsientoId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(p => p.AsientoReembolso)
                      .WithMany()
                      .HasForeignKey(p => p.AsientoReembolsoId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<EventoProcesado>(entity =>
            {
                entity.ToTable("EventosProcesados");

                // El EventoId lo genera la tienda: no se autogenera acá.
                entity.HasKey(e => e.EventoId);
                entity.Property(e => e.EventoId).ValueGeneratedNever();

                entity.Property(e => e.Tipo)
                      .HasMaxLength(50)
                      .IsRequired();

                entity.Property(e => e.Payload)
                      .IsRequired();

                entity.HasIndex(e => e.RecibidoEn);
            });

            modelBuilder.Entity<ImportacionConciliacion>(entity =>
            {
                entity.ToTable("ImportacionesConciliacion");

                // El hash del contenido es la identidad del archivo: subirlo dos
                // veces no duplica movimientos ni pisa la conciliación hecha.
                entity.Property(i => i.HashArchivo)
                      .HasMaxLength(64)
                      .IsRequired();

                entity.Property(i => i.Formato)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(i => i.NombreArchivo)
                      .HasMaxLength(200)
                      .IsRequired();

                entity.HasIndex(i => i.HashArchivo).IsUnique();
                entity.HasIndex(i => i.ImportadoEn);
            });

            modelBuilder.Entity<MovimientoExterno>(entity =>
            {
                entity.ToTable("MovimientosExternos");

                entity.Property(m => m.Origen)
                      .HasConversion<string>()
                      .HasMaxLength(30)
                      .IsRequired();

                entity.Property(m => m.Estado)
                      .HasConversion<string>()
                      .HasMaxLength(20)
                      .IsRequired();

                entity.Property(m => m.Monto).HasPrecision(18, 2);
                entity.Property(m => m.MontoEsperado).HasPrecision(18, 2);
                entity.Property(m => m.Diferencia).HasPrecision(18, 2);

                entity.Property(m => m.ReferenciaExterna).HasMaxLength(100);
                entity.Property(m => m.Descripcion).HasMaxLength(200);
                entity.Property(m => m.CuentaSugerida).HasMaxLength(20);

                // Los movimientos mueren con su lote; un pago con evidencia de
                // conciliación no se borra (Restrict).
                entity.HasOne(m => m.Importacion)
                      .WithMany(i => i.Movimientos)
                      .HasForeignKey(m => m.ImportacionConciliacionId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(m => m.Pago)
                      .WithMany()
                      .HasForeignKey(m => m.PagoRegistradoId)
                      .OnDelete(DeleteBehavior.Restrict);

                // Un pago se concilia una sola vez: la base hace cumplir la regla
                // del matching, no solo el service.
                entity.HasIndex(m => m.PagoRegistradoId)
                      .IsUnique()
                      .HasFilter("[PagoRegistradoId] IS NOT NULL");

                // La deduplicación por (origen, referencia) también la hace
                // cumplir la base: dos importaciones simultáneas no pueden
                // insertar la misma referencia (las filas sin referencia no
                // tienen identidad y quedan fuera del índice).
                entity.HasIndex(m => new { m.Origen, m.ReferenciaExterna })
                      .IsUnique()
                      .HasFilter("[ReferenciaExterna] IS NOT NULL");

                entity.HasIndex(m => m.Estado);
            });

            modelBuilder.Entity<TarjetaRegaloContabilizada>(entity =>
            {
                entity.ToTable("TarjetasRegaloContabilizadas");

                entity.Property(t => t.Tipo)
                      .HasConversion<string>()
                      .HasMaxLength(20)
                      .IsRequired();

                entity.Property(t => t.Monto).HasPrecision(18, 2);

                entity.HasOne(t => t.Asiento)
                      .WithMany()
                      .HasForeignKey(t => t.AsientoId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(t => t.EventoId);

                // Una compra se emite una sola vez y una tarjeta se anula una
                // sola vez: las filas sin referencia quedan fuera del índice.
                entity.HasIndex(t => new { t.Tipo, t.CompraTarjetaRegaloId })
                      .IsUnique()
                      .HasFilter("[CompraTarjetaRegaloId] IS NOT NULL");

                entity.HasIndex(t => new { t.Tipo, t.TarjetaRegaloId })
                      .IsUnique()
                      .HasFilter("[TarjetaRegaloId] IS NOT NULL");
            });

            base.OnModelCreating(modelBuilder);
        }
    }
}
