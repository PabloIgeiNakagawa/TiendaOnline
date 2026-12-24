using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    public enum Rol
    {
        [Display(Name = "Usuario")]
        Usuario,
        [Display(Name = "Administrador")]
        Administrador,
        [Display(Name = "Repartidor")]
        Repartidor
    }

    public class Usuario
    {
        [Key]
        public int UsuarioId { get; set; }

        [Required]
        public bool Activo { get; set; } = true;

        [Required]
        [MinLength(3)]
        [MaxLength(50)]
        public string Nombre { get; set; } = string.Empty;

        [Required]
        public Rol Rol { get; set; }

        [Required]
        [MinLength(3)]
        [MaxLength(50)]
        public string Apellido { get; set; } = string.Empty;

        public DateTime? FechaNacimiento { get; set; }
        [MaxLength(25)]
        public string? Telefono { get; set; }

        [Required]
        [MaxLength(50)]
        public string Email { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Contrasena { get; set; } = string.Empty;

        [Required]
        public DateTime FechaCreacion { get; set; } = DateTime.Now;

        public DateTime? UltimaFechaAlta { get; set; }

        public DateTime? UltimaFechaBaja { get; set; }

        public ICollection<Pedido> Pedidos { get; set; } = new List<Pedido>();
        public virtual ICollection<Direccion> Direcciones { get; set; } = new List<Direccion>();
        public virtual ICollection<FavoritoUsuario> Favoritos { get; set; } = new List<FavoritoUsuario>();
        public virtual ICollection<ResenaProducto> Resenas { get; set; } = new List<ResenaProducto>();
        public virtual ICollection<CodigoRecuperacion> CodigosRecuperacion { get; set; } = new List<CodigoRecuperacion>();
        public virtual ICollection<TarjetaRegalo> TarjetasRegaloCompradas { get; set; } = new List<TarjetaRegalo>();
        public virtual ICollection<CompraTarjetaRegalo> ComprasTarjetasRegalo { get; set; } = new List<CompraTarjetaRegalo>();

        // Segundo factor (TOTP) del panel admin: el secreto Base32 vive solo acá
        // y el flag dice si el login lo exige. Excluido del JSON de auditoría.
        [MaxLength(64)]
        public string? TotpSecret { get; set; }
        public bool DosFactoresHabilitado { get; set; }
    }

}
