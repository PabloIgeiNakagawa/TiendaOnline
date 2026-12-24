namespace TiendaOnline.Application.Payment
{
    public class InfoPagoDto
    {
        public int PedidoId { get; set; }
        public decimal MontoPagado { get; set; }
        public string Estado { get; set; } = string.Empty;
        public string TransaccionId { get; set; } = string.Empty;

        /// <summary>Referencia externa cruda de MP: número de pedido o GIFTCARD-{id}.</summary>
        public string ExternalReference { get; set; } = string.Empty;
    }
}
