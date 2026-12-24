namespace TiendaOnline.Application.Common.Interfaces
{
    public interface IEmailService
    {
        Task EnviarEmailAsync(string destino, string asunto, string cuerpoHtml);
        Task EnviarConfirmacionPedidoAsync(string destinoEmail, string nombreUsuario, int pedidoId, decimal total);
        Task EnviarEmailPagoExitosoAsync(string destinoEmail, string nombreUsuario, int pedidoId, decimal total);
        Task EnviarEmailPagoRechazadoAsync(string destinoEmail, string nombreUsuario, int pedidoId, decimal total);
        Task EnviarEmailPagoReembolsadoAsync(string destinoEmail, string nombreUsuario, int pedidoId, decimal total);
        Task EnviarEmailPedidoVencidoAsync(string destinoEmail, string nombreUsuario, int pedidoId, decimal total);
        Task EnviarEmailPedidoEntregadoAsync(string destinoEmail, string nombreUsuario, int pedidoId);
        Task EnviarEmailComprobanteRecibidoAsync(string destinoEmail, int pedidoId);
        Task EnviarEmailResetPasswordAsync(string destinoEmail, string nombreUsuario, string token);
        Task EnviarEmailPasswordCambiadaAsync(string destinoEmail, string nombreUsuario);
        Task EnviarTarjetaRegaloAsync(string destinoEmail, string nombreDestinatario, string[] codigos, decimal monto, DateTime? fechaVencimiento, string? mensaje);
    }
}
