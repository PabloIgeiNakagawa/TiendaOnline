namespace TiendaOnline.Application.Payment
{
    public class InfoPagoDto
    {
        public int PedidoId { get; set; }
        public decimal MontoPagado { get; set; }
        public string Estado { get; set; } = string.Empty;
        public string TransaccionId { get; set; } = string.Empty;
    }
}
