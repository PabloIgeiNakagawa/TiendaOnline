using Hangfire;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.TarjetasRegalo;

namespace TiendaOnline.Infrastructure.Services.TarjetasRegalo
{
    /// <summary>
    /// Encolado del email con los códigos de tarjetas de regalo. Se llama
    /// siempre después del commit: un rollback no puede mandar códigos que
    /// nunca existieron en la base.
    /// </summary>
    internal static class TarjetaRegaloEmails
    {
        public static void Encolar(TarjetaRegaloDto tarjeta, string[] codigos)
        {
            BackgroundJob.Enqueue<IEmailService>(x => x.EnviarTarjetaRegaloAsync(
                tarjeta.DestinatarioEmail,
                tarjeta.DestinatarioNombre,
                codigos,
                tarjeta.MontoInicial,
                tarjeta.FechaVencimiento,
                tarjeta.Mensaje));
        }
    }
}
