using System.Globalization;

namespace TiendaOnline.Application.Envios
{
    /// <summary>
    /// Lectura única del umbral de envío gratis (AppSettings Envios:EnvioGratisDesde).
    /// El panel guarda el número en formato invariant; un valor no numérico o menor
    /// o igual a cero equivale a deshabilitado (0). Lo comparten la cotización y la
    /// landing del home para que el texto publicitario no prometa otra cifra.
    /// </summary>
    public static class UmbralEnvioGratis
    {
        public const string ValorDeshabilitado = "0";

        public static decimal Leer(string? valor)
        {
            return decimal.TryParse(valor?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var monto) && monto > 0m
                ? monto
                : 0m;
        }
    }
}
