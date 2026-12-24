namespace TiendaOnline.Application.Payment
{
    public class PedidoPagoDto
    {
        public int PedidoId { get; set; }
        public string EmailUsuario { get; set; } = string.Empty;
        public string NombreUsuario { get; set; } = string.Empty;
        public List<ItemPagoDto> Items { get; set; } = new();
        public decimal CostoEnvio { get; set; }

        /// <summary>Parte del total cubierta por una gift card (0 = sin canje).</summary>
        public decimal MontoConTarjetaRegalo { get; set; }
    }

    public class ItemPagoDto
    {
        public string Nombre { get; set; } = string.Empty;
        public int Cantidad { get; set; }
        public decimal PrecioUnitario { get; set; }
    }
}
