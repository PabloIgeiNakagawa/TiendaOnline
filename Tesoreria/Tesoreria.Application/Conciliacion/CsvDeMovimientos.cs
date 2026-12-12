using System.Globalization;
using System.Text;

namespace Tesoreria.Application.Conciliacion
{
    /// <summary>
    /// Parser puro de los CSV de conciliación (liquidaciones de MercadoPago y
    /// extractos bancarios). No toca la base: valida y normaliza, y un archivo
    /// con cualquier fila ilegible se rechaza entero para no conciliar plata mal
    /// leída. Acepta separador ';' o ',', coma o punto decimal, campos
    /// entrecomillados y cabeceras con alias en inglés o español.
    /// </summary>
    public class CsvDeMovimientos : ICsvDeMovimientos
    {
        public const int MaximoFilas = 5000;

        private const int MaximoErroresInformados = 100;
        private const int MaximoReferencia = 100;
        private const int MaximoDescripcion = 200;

        private static readonly string[] AliasesFecha =
        {
            "date", "fecha", "fecha liquidacion", "fecha de liquidacion",
            "fecha valor", "fecha operacion", "fecha de operacion"
        };

        private static readonly string[] AliasesReferencia =
        {
            "source id", "id", "referencia", "comprobante", "nro comprobante",
            "numero comprobante", "nro de comprobante", "numero de comprobante",
            "transaction id", "id transaccion", "id de transaccion"
        };

        private static readonly string[] AliasesMonto =
        {
            "settlement net amount", "settlement neto", "net amount", "neto",
            "importe", "importe neto", "monto", "amount", "total"
        };

        private static readonly string[] AliasesDescripcion =
        {
            "description", "descripcion", "concepto", "detalle",
            "detalle movimiento", "observaciones"
        };

        private static readonly string[] FormatosFecha =
        {
            "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
            "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssK",
            "dd/MM/yyyy", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss",
            "dd-MM-yyyy", "dd-MM-yyyy HH:mm"
        };

        // La fecha del archivo es la de la fuente, no la de importación: se
        // interpreta como fecha local, sin conversiones de zona horaria.
        private static readonly CultureInfo CulturaArgentina = CultureInfo.GetCultureInfo("es-AR");

        public ResultadoParseoCsv Parsear(string contenido, FormatoCsv formato)
        {
            var movimientos = new List<MovimientoCsvDto>();
            var errores = new List<ErrorCsv>();
            var erroresCortados = false;

            void AgregarError(int linea, string detalle)
            {
                if (errores.Count < MaximoErroresInformados)
                    errores.Add(new ErrorCsv(linea, detalle));
                else if (!erroresCortados)
                {
                    erroresCortados = true;
                    errores.Add(new ErrorCsv(linea, "Se encontraron más errores; se informan los primeros 100."));
                }
            }

            if (string.IsNullOrWhiteSpace(contenido))
            {
                AgregarError(0, "El archivo está vacío.");
                return new ResultadoParseoCsv(movimientos, errores, 0);
            }

            var lineas = contenido
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n');

            var indiceCabecera = Array.FindIndex(lineas, l => !string.IsNullOrWhiteSpace(l));
            if (indiceCabecera < 0)
            {
                AgregarError(0, "El archivo está vacío.");
                return new ResultadoParseoCsv(movimientos, errores, 0);
            }

            var numeroLineaCabecera = indiceCabecera + 1;
            var cabecera = lineas[indiceCabecera].TrimStart('\uFEFF');

            var separador = DetectarSeparador(cabecera);
            if (separador is null)
            {
                AgregarError(numeroLineaCabecera, "No se pudo detectar el separador: se esperaba ';' o ','.");
                return new ResultadoParseoCsv(movimientos, errores, 0);
            }

            if (!TrySeparar(cabecera, separador.Value, out var camposCabecera, out var errorCabecera))
            {
                AgregarError(numeroLineaCabecera, errorCabecera!);
                return new ResultadoParseoCsv(movimientos, errores, 0);
            }

            var normalizada = camposCabecera.Select(Normalizar).ToList();
            var columnaFecha = BuscarColumna(normalizada, AliasesFecha);
            var columnaMonto = BuscarColumna(normalizada, AliasesMonto);
            var columnaReferencia = BuscarColumna(normalizada, AliasesReferencia);
            var columnaDescripcion = BuscarColumna(normalizada, AliasesDescripcion);

            var faltantes = new List<string>();
            if (columnaFecha < 0) faltantes.Add("fecha (DATE/FECHA)");
            if (columnaMonto < 0) faltantes.Add("importe (SETTLEMENT_NET_AMOUNT/IMPORTE)");

            if (faltantes.Count > 0)
            {
                AgregarError(
                    numeroLineaCabecera,
                    $"La cabecera no tiene la columna de {string.Join(" ni la de ", faltantes)}.");
                return new ResultadoParseoCsv(movimientos, errores, 0);
            }

            var filasLeidas = 0;

            for (var i = indiceCabecera + 1; i < lineas.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lineas[i])) continue;

                if (filasLeidas >= MaximoFilas)
                {
                    AgregarError(i + 1, $"El archivo supera el máximo de {MaximoFilas} filas.");
                    break;
                }

                filasLeidas++;
                var numeroLinea = i + 1;

                if (!TrySeparar(lineas[i], separador.Value, out var campos, out var errorFila))
                {
                    AgregarError(numeroLinea, errorFila!);
                    continue;
                }

                var textoFecha = Campo(campos, columnaFecha);
                if (!TryParsearFecha(textoFecha, out var fecha))
                {
                    AgregarError(numeroLinea, $"Fecha inválida: '{textoFecha}'.");
                    continue;
                }

                var textoMonto = Campo(campos, columnaMonto);
                if (!TryParsearMonto(textoMonto, out var monto))
                {
                    AgregarError(numeroLinea, $"Importe inválido: '{textoMonto}'.");
                    continue;
                }

                if (monto <= 0)
                {
                    AgregarError(numeroLinea, "El importe debe ser mayor a cero.");
                    continue;
                }

                var referencia = Campo(campos, columnaReferencia);
                if (referencia.Length > MaximoReferencia)
                {
                    AgregarError(numeroLinea, $"La referencia supera los {MaximoReferencia} caracteres.");
                    continue;
                }

                var descripcion = Campo(campos, columnaDescripcion);
                if (descripcion.Length > MaximoDescripcion)
                    descripcion = descripcion[..MaximoDescripcion];

                movimientos.Add(new MovimientoCsvDto(
                    fecha,
                    referencia,
                    monto,
                    descripcion.Length == 0 ? null : descripcion));
            }

            if (filasLeidas == 0 && errores.Count == 0)
                AgregarError(numeroLineaCabecera, "El archivo no tiene movimientos.");

            return new ResultadoParseoCsv(movimientos, errores, filasLeidas);
        }

        private static char? DetectarSeparador(string cabecera)
        {
            var puntoYComa = ContarFueraDeComillas(cabecera, ';');
            var coma = ContarFueraDeComillas(cabecera, ',');

            if (puntoYComa == 0 && coma == 0) return null;
            if (puntoYComa == coma) return ';';
            return puntoYComa > coma ? ';' : ',';
        }

        private static int ContarFueraDeComillas(string linea, char buscado)
        {
            var enComillas = false;
            var total = 0;

            foreach (var c in linea)
            {
                if (c == '"') enComillas = !enComillas;
                else if (c == buscado && !enComillas) total++;
            }

            return total;
        }

        private static bool TrySeparar(string linea, char separador, out List<string> campos, out string? error)
        {
            campos = new List<string>();
            error = null;
            var actual = new StringBuilder();
            var enComillas = false;

            for (var i = 0; i < linea.Length; i++)
            {
                var c = linea[i];

                if (c == '"')
                {
                    // Comilla escapada dentro de un campo entrecomillado ("").
                    if (enComillas && i + 1 < linea.Length && linea[i + 1] == '"')
                    {
                        actual.Append('"');
                        i++;
                    }
                    else
                    {
                        enComillas = !enComillas;
                    }
                }
                else if (c == separador && !enComillas)
                {
                    campos.Add(actual.ToString().Trim());
                    actual.Clear();
                }
                else
                {
                    actual.Append(c);
                }
            }

            if (enComillas)
            {
                error = "La fila tiene una comilla sin cerrar.";
                return false;
            }

            campos.Add(actual.ToString().Trim());
            return true;
        }

        private static string Campo(List<string> campos, int indice)
            => indice >= 0 && indice < campos.Count ? campos[indice].Trim() : string.Empty;

        private static int BuscarColumna(List<string> cabecera, string[] aliases)
        {
            for (var i = 0; i < cabecera.Count; i++)
            {
                if (aliases.Contains(cabecera[i], StringComparer.Ordinal))
                    return i;
            }

            return -1;
        }

        private static string Normalizar(string valor)
        {
            var sinAcentos = valor
                .Trim()
                .Normalize(NormalizationForm.FormD);

            var sb = new StringBuilder(sinAcentos.Length);

            foreach (var c in sinAcentos)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                    continue;

                if (char.IsWhiteSpace(c) || c is '_' or '-' or '.')
                {
                    if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                    continue;
                }

                if (c == '"' || c == '\uFEFF') continue;

                sb.Append(char.ToLowerInvariant(c));
            }

            return sb.ToString().Trim();
        }

        private static bool TryParsearFecha(string texto, out DateTime fecha)
        {
            fecha = default;

            if (string.IsNullOrWhiteSpace(texto)) return false;

            if (DateTime.TryParseExact(
                    texto.Trim(), FormatosFecha, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out fecha))
            {
                return true;
            }

            // Fallback por si la fuente trae un formato regional no listado.
            return DateTime.TryParse(texto.Trim(), CulturaArgentina, DateTimeStyles.None, out fecha);
        }

        /// <summary>
        /// Importes de fuentes mezcladas: '1.234,56' y '1,234.56' dicen lo mismo.
        /// Con un solo separador, el grupo de 3 dígitos final es miles; 1 o 2
        /// dígitos son decimales. Sin separadores es un entero.
        /// </summary>
        private static bool TryParsearMonto(string texto, out decimal monto)
        {
            monto = 0;

            var limpio = texto
                .Trim()
                .Replace("$", "")
                .Replace("\u00A0", "")
                .Replace(" ", "");

            if (limpio.Length == 0) return false;

            var negativo = false;

            if (limpio.StartsWith('(') && limpio.EndsWith(')'))
            {
                negativo = true;
                limpio = limpio[1..^1];
            }

            if (limpio.StartsWith('-'))
            {
                negativo = !negativo;
                limpio = limpio[1..];
            }
            else if (limpio.StartsWith('+'))
            {
                limpio = limpio[1..];
            }

            if (limpio.Length == 0) return false;

            if (limpio.Any(c => !char.IsDigit(c) && c != '.' && c != ','))
                return false;

            var ultimaComa = limpio.LastIndexOf(',');
            var ultimoPunto = limpio.LastIndexOf('.');
            string normalizado;

            if (ultimaComa >= 0 && ultimoPunto >= 0)
            {
                var decimalSeparador = ultimaComa > ultimoPunto ? ',' : '.';
                var milesSeparador = decimalSeparador == ',' ? '.' : ',';
                normalizado = limpio
                    .Replace(milesSeparador.ToString(), string.Empty)
                    .Replace(decimalSeparador, '.');
            }
            else if (ultimaComa >= 0 || ultimoPunto >= 0)
            {
                var separador = ultimaComa >= 0 ? ',' : '.';
                var partes = limpio.Split(separador);

                // Grupos de miles válidos: 1 a 3 dígitos antes del primer
                // separador y grupos de exactamente 3 después. "1.234" son mil
                // doscientos treinta y cuatro; "1500.750" es un decimal de 3
                // posiciones (no 1.500.750) y "0.500" tampoco son quinientos.
                var esMiles = partes[0].Length is >= 1 and <= 3
                    && partes[0] != "0"
                    && partes.Skip(1).All(p => p.Length == 3);

                normalizado = esMiles
                    ? string.Concat(partes)
                    : string.Join('.', partes);
            }
            else
            {
                normalizado = limpio;
            }

            if (!decimal.TryParse(
                    normalizado, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out monto))
            {
                return false;
            }

            // Los importes del ledger son a 2 decimales: un tercer decimal
            // significativo es un dato mal leído, no algo para redondear en
            // silencio. Los ceros de más ("10.500") sí se aceptan.
            var redondeado = decimal.Round(monto, 2, MidpointRounding.AwayFromZero);
            if (redondeado != monto)
                return false;

            monto = redondeado;
            if (negativo) monto = -monto;
            return true;
        }
    }
}
