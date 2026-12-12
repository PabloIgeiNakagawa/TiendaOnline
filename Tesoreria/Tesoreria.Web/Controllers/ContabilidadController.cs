using Microsoft.AspNetCore.Mvc;
using Tesoreria.Application.Contabilidad;

namespace Tesoreria.Web.Controllers
{
    [ApiController]
    [Route("api")]
    public class ContabilidadController : ControllerBase
    {
        private readonly IAsientoQueryService _asientos;

        public ContabilidadController(IAsientoQueryService asientos) => _asientos = asientos;

        [HttpGet("asientos")]
        public async Task<ActionResult<IReadOnlyList<AsientoResumenDto>>> Asientos(
            [FromQuery] int? cuentaId,
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            CancellationToken ct)
            => Ok(await _asientos.ObtenerAsientosAsync(cuentaId, desde, hasta, ct));

        [HttpGet("asientos/{id:int}")]
        public async Task<ActionResult<AsientoDetalleDto>> Asiento(int id, CancellationToken ct)
        {
            var asiento = await _asientos.ObtenerAsientoAsync(id, ct);
            return asiento is null ? NotFound() : Ok(asiento);
        }

        [HttpGet("balance")]
        public async Task<ActionResult<BalanceDto>> Balance(CancellationToken ct)
            => Ok(await _asientos.ObtenerBalanceAsync(ct));
    }
}
