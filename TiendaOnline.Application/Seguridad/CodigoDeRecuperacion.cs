using System.Security.Cryptography;
using System.Text;

namespace TiendaOnline.Application.Seguridad
{
    /// <summary>
    /// Códigos de recuperación del 2FA: se muestran una sola vez y en la base
    /// queda solo el hash SHA-256. Formato XXXX-XXXX con un alfabeto sin
    /// caracteres que se confunden al tipear (0/O, 1/I/L).
    /// </summary>
    public static class CodigoDeRecuperacion
    {
        private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public static string Generar()
        {
            Span<char> caracteres = stackalloc char[8];
            for (var i = 0; i < caracteres.Length; i++)
                caracteres[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)];

            return $"{new string(caracteres[..4])}-{new string(caracteres[4..])}";
        }

        public static string Normalizar(string codigo)
            => (codigo ?? string.Empty).Replace("-", "").Replace(" ", "").ToUpperInvariant();

        public static string Hashear(string codigo)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalizar(codigo))));
    }
}
