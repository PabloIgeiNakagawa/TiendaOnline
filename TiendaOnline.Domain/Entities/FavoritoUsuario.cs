namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Producto guardado por un usuario. Una fila por (usuario, producto): el corazón
    /// del catálogo y de la ficha, y la página /Favoritos se leen de acá. El índice
    /// único de (UsuarioId, ProductoId) es la última línea contra duplicados.
    /// </summary>
    public class FavoritoUsuario
    {
        public int FavoritoUsuarioId { get; set; }

        public int UsuarioId { get; set; }
        public Usuario? Usuario { get; set; }

        public int ProductoId { get; set; }
        public Producto? Producto { get; set; }

        public DateTime FechaAgregado { get; set; } = DateTime.Now;
    }
}
