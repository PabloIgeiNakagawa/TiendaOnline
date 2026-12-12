using Tesoreria.Application.Contabilidad;
using Tesoreria.Application.Eventos;

namespace Tesoreria.Tests.Application
{
    /// <summary>
    /// El contrato con la tienda viaja por strings (tipo de evento, método de
    /// pago, motivo de reembolso): el espejo duplicado no lo valida el compilador,
    /// así que estos literales son la alarma si un lado cambia sin el otro.
    /// </summary>
    public class ContratoDeEventosTests
    {
        [Fact]
        public void TiposDeEvento_SonLosQuePublicaLaTienda()
        {
            Assert.Equal("pago.aprobado", TiposEventoTesoreria.PagoAprobado);
            Assert.Equal("pago.reembolsado", TiposEventoTesoreria.PagoReembolsado);
        }

        [Fact]
        public void MetodosDePago_SonLosQuePublicaLaTienda()
        {
            Assert.Equal(
                new[] { "Efectivo", "MercadoPago", "Transferencia" },
                ContabilizadorDeEventos.MetodosDePagoValidos.OrderBy(m => m, StringComparer.Ordinal));
        }

        [Fact]
        public void MotivosDeReembolso_SonLosQuePublicaLaTienda()
        {
            Assert.Equal(
                new[] { "cancelacion", "devolucion_mp" },
                ContabilizadorDeEventos.MotivosDeReembolsoValidos.OrderBy(m => m, StringComparer.Ordinal));
        }
    }
}
