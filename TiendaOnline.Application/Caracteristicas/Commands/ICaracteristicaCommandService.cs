namespace TiendaOnline.Application.Caracteristicas.Commands
{
    public interface ICaracteristicaCommandService
    {
        // El campo pertenece a la categoría dueña. Un duplicado en la misma
        // categoría se rechaza con CaracteristicaNoValidaException.
        Task CrearAsync(int categoriaId, string nombre, int orden, CancellationToken ct = default);
        Task EditarAsync(int caracteristicaCategoriaId, string nombre, int orden, CancellationToken ct = default);

        // Baja física: se borran también los valores cargados en los productos
        // de esa categoría (son datos sin significado sin la definición).
        Task EliminarAsync(int caracteristicaCategoriaId, CancellationToken ct = default);
    }
}
