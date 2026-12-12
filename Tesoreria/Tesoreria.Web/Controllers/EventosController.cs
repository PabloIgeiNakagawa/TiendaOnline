using Microsoft.AspNetCore.Mvc;
using Tesoreria.Application.Eventos;

namespace Tesoreria.Web.Controllers
{
    [ApiController]
    [Route("api/eventos")]
    public class EventosController : ControllerBase
    {
        private readonly IEventoIngestaService _ingesta;

        public EventosController(IEventoIngestaService ingesta) => _ingesta = ingesta;

        /// <summary>
        /// Recibe un evento de dinero de la tienda. Responde 2xx tanto para un
        /// evento nuevo como para un duplicado: el publicador marca publicado en
        /// ambos casos. Un evento inválido queda 400 y el emisor lo reintenta.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Recibir([FromBody] EventoEntranteDto evento, CancellationToken ct)
        {
            var resultado = await _ingesta.ProcesarAsync(evento, ct);

            return resultado.Resultado switch
            {
                ResultadoIngesta.Aplicado => Ok(new { estado = "aplicado" }),
                ResultadoIngesta.Duplicado => Ok(new { estado = "duplicado", detalle = resultado.Detalle }),
                ResultadoIngesta.TipoDesconocido => BadRequest(new { estado = "tipo_desconocido", detalle = resultado.Detalle }),
                _ => BadRequest(new { estado = "invalido", detalle = resultado.Detalle })
            };
        }
    }
}
