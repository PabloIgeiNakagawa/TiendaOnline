using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace TiendaOnline.Application.Seguridad
{
    /// <summary>
    /// TOTP RFC 6238 (SHA-1, 6 dígitos, ventana de 30 s) sin dependencias: el
    /// secreto Base32 y la verificación viven acá, compartidos por el alta y el
    /// login. La ventana acepta ±1 período por el desfasaje de reloj del teléfono.
    /// </summary>
    public static class Totp
    {
        private const string AlfabetoBase32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        private const int Periodo = 30;
        private const int Digitos = 6;

        public static string GenerarSecreto()
            => Base32Codificar(RandomNumberGenerator.GetBytes(20));

        public static string GenerarUri(string secreto, string email)
        {
            // El link que se pega en Google Authenticator / Authy: el usuario
            // puede tipear el secreto a mano si el link no abre en el teléfono.
            var etiqueta = Uri.EscapeDataString($"TiendaOnline:{email}");
            return $"otpauth://totp/{etiqueta}?secret={secreto}&issuer=TiendaOnline&algorithm=SHA1&digits={Digitos}&period={Periodo}";
        }

        /// <summary>Código del período actual: lo usan los tests y el alta guiada.</summary>
        public static string GenerarCodigoActual(string secreto, DateTimeOffset? ahora = null)
        {
            var clave = Base32Decodificar(secreto);
            var contador = ahora.GetValueOrDefault(DateTimeOffset.UtcNow).ToUnixTimeSeconds() / Periodo;
            return GenerarCodigo(clave, contador);
        }

        public static bool CodigoValido(string secreto, string codigo, DateTimeOffset? ahora = null, int ventana = 1)
        {
            var normalizado = (codigo ?? string.Empty).Trim().Replace(" ", "").Replace("-", "");
            if (normalizado.Length != Digitos || !normalizado.All(char.IsAsciiDigit)) return false;

            var clave = Base32Decodificar(secreto);
            if (clave.Length == 0) return false;

            var contador = ahora.GetValueOrDefault(DateTimeOffset.UtcNow).ToUnixTimeSeconds() / Periodo;
            var candidato = Encoding.ASCII.GetBytes(normalizado);

            for (var offset = -ventana; offset <= ventana; offset++)
            {
                var esperado = Encoding.ASCII.GetBytes(GenerarCodigo(clave, contador + offset));
                if (CryptographicOperations.FixedTimeEquals(esperado, candidato))
                    return true;
            }

            return false;
        }

        private static string GenerarCodigo(byte[] clave, long contador)
        {
            Span<byte> mensaje = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(mensaje, contador);

            Span<byte> hash = stackalloc byte[20];
            HMACSHA1.HashData(clave, mensaje, hash);

            // Truncamiento dinámico del RFC 4226: los 4 bits bajos del último
            // byte eligen el offset de los 4 bytes que forman el número.
            var desplazamiento = hash[^1] & 0x0F;
            var binario = ((hash[desplazamiento] & 0x7F) << 24)
                | (hash[desplazamiento + 1] << 16)
                | (hash[desplazamiento + 2] << 8)
                | hash[desplazamiento + 3];

            return (binario % 1_000_000).ToString("D6");
        }

        private static string Base32Codificar(byte[] datos)
        {
            var salida = new StringBuilder((datos.Length * 8 + 4) / 5);
            int buffer = 0, bits = 0;

            foreach (var dato in datos)
            {
                buffer = (buffer << 8) | dato;
                bits += 8;

                while (bits >= 5)
                {
                    salida.Append(AlfabetoBase32[(buffer >> (bits - 5)) & 31]);
                    bits -= 5;
                }
            }

            if (bits > 0)
                salida.Append(AlfabetoBase32[(buffer << (5 - bits)) & 31]);

            return salida.ToString();
        }

        private static byte[] Base32Decodificar(string texto)
        {
            var limpio = (texto ?? string.Empty)
                .Trim()
                .Replace(" ", "")
                .Replace("-", "")
                .TrimEnd('=')
                .ToUpperInvariant();

            var salida = new List<byte>(limpio.Length * 5 / 8);
            int buffer = 0, bits = 0;

            foreach (var caracter in limpio)
            {
                var valor = AlfabetoBase32.IndexOf(caracter);
                if (valor < 0) return Array.Empty<byte>();

                buffer = (buffer << 5) | valor;
                bits += 5;

                if (bits >= 8)
                {
                    salida.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                    bits -= 8;
                }
            }

            return salida.ToArray();
        }
    }
}
