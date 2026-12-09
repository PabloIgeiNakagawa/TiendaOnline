using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    public class Direccion
    {
        [Key]
        public int DireccionId { get; set; }

        [Required]
        [MaxLength(20)]
        public string Etiqueta { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Calle { get; set; } = string.Empty;

        [Required]
        [MaxLength(10)]
        public string Numero { get; set; } = string.Empty;

        [MaxLength(20)]
        public string? Piso { get; set; }

        [MaxLength(20)]
        public string? Departamento { get; set; }

        [MaxLength(250)]
        public string? Observaciones { get; set; }

        [Required]
        [MaxLength(100)]
        public string Localidad { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Provincia { get; set; } = string.Empty;

        [Required]
        [MaxLength(15)]
        public string CodigoPostal { get; set; } = string.Empty;

        public bool EsPrincipal { get; set; } = false;

        public bool Activo { get; set; } = true;

        // Relación con Usuario
        [Required]
        public int UsuarioId { get; set; }
        public virtual Usuario Usuario { get; set; } = null!;
    }
}
