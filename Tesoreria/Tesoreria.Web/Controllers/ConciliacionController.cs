using System.Text;
using Microsoft.AspNetCore.Mvc;
using Tesoreria.Application.Conciliacion;
using Tesoreria.Domain.Exceptions;

namespace Tesoreria.Web.Controllers
{
    /// <summary>
    /// API de conciliación del backoffice: importar lotes CSV, correr el matching
    /// contra los pagos aprobados, registrar arqueos de caja y leer el resumen.
    /// Importar no concilia: el lote se puede revisar antes del paso explícito.
    /// </summary>
    [ApiController]
    [Route("api/conciliacion")]
    public class ConciliacionController : ControllerBase
    {
        private const long TamanoMaximoArchivo = 2 * 1024 * 1024;

        private readonly IConciliacionService _conciliacion;

        public ConciliacionController(IConciliacionService conciliacion) => _conciliacion = conciliacion;

        /// <summary>
        /// Importa un CSV multipart (campo 'archivo'). El formato define el
        /// origen: mercadoPago mira pagos MP y banco mira transferencias.
        /// Un lote inválido responde 400 con la línea de cada error y no graba nada.
        /// </summary>
        [HttpPost("importaciones")]
        [RequestSizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Importar(
            IFormFile? archivo,
            [FromQuery] string? formato,
            CancellationToken ct)
        {
            var formatoCsv = formato?.Trim().ToLowerInvariant() switch
            {
                "mercadopago" => FormatoCsv.MercadoPago,
                "banco" => FormatoCsv.Banco,
                _ => (FormatoCsv?)null
            };

            if (formatoCsv is null)
                return BadRequest(new { error = "Formato desconocido: usá 'mercadoPago' o 'banco'." });

            if (archivo is null || archivo.Length == 0)
                return BadRequest(new { error = "Falta el archivo CSV." });

            if (archivo.Length > TamanoMaximoArchivo)
                return BadRequest(new { error = "El archivo supera el tamaño máximo de 2 MB." });

            string contenido;
            using (var reader = new StreamReader(
                       archivo.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                contenido = await reader.ReadToEndAsync(ct);
            }

            var resultado = await _conciliacion.ImportarCsvAsync(
                new ImportarCsvRequest(Path.GetFileName(archivo.FileName), contenido, formatoCsv.Value),
                ct);

            if (!resultado.Importado && !resultado.ArchivoDuplicado)
                return BadRequest(resultado);

            return Ok(resultado);
        }

        /// <summary>Corre el matching de pendientes y ambiguos. Es idempotente: repetirlo no duplica matches.</summary>
        [HttpPost("conciliar")]
        public async Task<ActionResult<ResultadoConciliacionDto>> Conciliar(CancellationToken ct)
            => Ok(await _conciliacion.ConciliarPendientesAsync(ct));

        /// <summary>Registra el arqueo de caja contra el saldo de Caja a esa fecha.</summary>
        [HttpPost("arqueos")]
        public async Task<IActionResult> Arqueo([FromBody] RegistrarArqueoRequest request, CancellationToken ct)
        {
            try
            {
                return Ok(await _conciliacion.RegistrarArqueoAsync(request, ct));
            }
            catch (ConciliacionInvalidaException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>Panel: últimos movimientos y lotes, totales de toda la conciliación.</summary>
        [HttpGet("resumen")]
        public async Task<ActionResult<ResumenConciliacionDto>> Resumen(CancellationToken ct)
            => Ok(await _conciliacion.ObtenerResumenAsync(ct));
    }
}
