namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Código de recuperación del segundo factor: se guarda hasheado y de un solo
    /// uso. Diez por usuario; al activar 2FA se regeneran todos.
    /// </summary>
    public class CodigoRecuperacion
    {
        public int CodigoRecuperacionId { get; set; }

        public int UsuarioId { get; set; }
        public Usuario? Usuario { get; set; }

        public string CodigoHash { get; set; } = string.Empty;

        public bool Usado { get; set; }

        public DateTime? FechaUso { get; set; }
    }
}
