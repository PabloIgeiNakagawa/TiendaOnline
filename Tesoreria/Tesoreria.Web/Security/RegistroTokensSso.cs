using System.Collections.Concurrent;

namespace Tesoreria.Web.Security
{
    /// <summary>
    /// Nonce de un solo uso para el token de SSO: cada jti se consume en el
    /// primer /sso que lo presenta y no puede volver a abrir sesión (un token
    /// reusado desde el historial del navegador o un log del hosting deja de
    /// servir). Las entradas se recuerdan hasta la expiración del token; después
    /// la propia validación de firma y vigencia lo rechaza. El estado vive en
    /// memoria del proceso: alcanza para un despliegue de instancia única.
    /// </summary>
    public sealed class RegistroTokensSso
    {
        private static readonly TimeSpan IntervaloDePoda = TimeSpan.FromMinutes(1);

        private readonly ConcurrentDictionary<string, DateTimeOffset> _usados = new();
        private readonly object _poda = new();
        private DateTimeOffset _proximaPoda = DateTimeOffset.MinValue;

        /// <summary>
        /// Marca el nonce como consumido. Devuelve true solo la primera vez;
        /// un token repetido o sin jti devuelve false.
        /// </summary>
        public bool RegistrarUso(string? tokenId, DateTimeOffset expira)
        {
            if (string.IsNullOrWhiteSpace(tokenId))
                return false;

            var ahora = DateTimeOffset.UtcNow;
            Podar(ahora);

            return _usados.TryAdd(tokenId, expira);
        }

        private void Podar(DateTimeOffset ahora)
        {
            if (ahora < _proximaPoda)
                return;

            lock (_poda)
            {
                if (ahora < _proximaPoda)
                    return;

                _proximaPoda = ahora.Add(IntervaloDePoda);
                foreach (var usado in _usados)
                {
                    if (usado.Value <= ahora)
                        _usados.TryRemove(usado);
                }
            }
        }
    }
}
