using System.Security.Cryptography;
using System.Text;

namespace TiendaOnline.Application.TarjetasRegalo
{
    /// <summary>
    /// Código público de una tarjeta de regalo: TS-XXXX-XXXX-XXXX. Se genera con
    /// CSPRNG sobre un alfabeto sin caracteres ambiguos (sin 0/O/1/I) y se
    /// normaliza siempre al mismo formato antes de buscar o guardar.
    /// </summary>
    public static class CodigoTarjetaRegalo
    {
        public const string Prefijo = "TS";
        public const int LargoSinPrefijo = 12;
        private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public static string Generar()
        {
            var caracteres = new char[LargoSinPrefijo];
            for (var i = 0; i < caracteres.Length; i++)
            {
                caracteres[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)];
            }

            var limpio = new string(caracteres);
            return Formatear(limpio);
        }

        /// <summary>
        /// Acepta el código con o sin guiones, espacios o minúsculas y devuelve
        /// el formato canónico. Null si no tiene la forma esperada (nunca se
        /// consulta la base con basura).
        /// </summary>
        public static string? Normalizar(string? codigo)
        {
            if (string.IsNullOrWhiteSpace(codigo))
                return null;

            var limpio = new StringBuilder(codigo.Length);
            foreach (var caracter in codigo)
            {
                if (char.IsLetterOrDigit(caracter))
                    limpio.Append(char.ToUpperInvariant(caracter));
            }

            var texto = limpio.ToString();
            if (texto.StartsWith(Prefijo, StringComparison.Ordinal))
                texto = texto[Prefijo.Length..];

            if (texto.Length != LargoSinPrefijo)
                return null;

            foreach (var caracter in texto)
            {
                if (!Alfabeto.Contains(caracter))
                    return null;
            }

            return Formatear(texto);
        }

        /// <summary>Vista para listados: TS-****-****-ABCD (el código completo solo lo ve su dueño/admin).</summary>
        public static string Enmascarar(string codigo)
        {
            var normalizado = Normalizar(codigo) ?? codigo;
            return normalizado.Length >= 4
                ? $"{Prefijo}-****-****-{normalizado[^4..]}"
                : $"{Prefijo}-****-****-****";
        }

        private static string Formatear(string limpio) =>
            $"{Prefijo}-{limpio[..4]}-{limpio[4..8]}-{limpio[8..]}";
    }
}
