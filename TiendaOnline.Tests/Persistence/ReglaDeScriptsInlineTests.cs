using System.Text.RegularExpressions;
using Xunit;

namespace TiendaOnline.Tests.Persistence
{
    /// <summary>
    /// La CSP solo permite scripts desde archivos propios: un bloque script
    /// inline ejecutable quedaría bloqueado en el navegador. Los bloques de
    /// datos (type="application/json") no ejecutan y siguen permitidos.
    /// </summary>
    public class ReglaDeScriptsInlineTests
    {
        [Fact]
        public void Vistas_SinScriptsInlineEjecutables()
        {
            var dirWeb = BuscarProyectoWeb();
            var ofensores = new List<string>();
            var patronInline = new Regex(
                "<script(?![^>]*\\bsrc\\s*=)(?![^>]*\\btype\\s*=\\s*\"application/json\")",
                RegexOptions.IgnoreCase);

            foreach (var archivo in Directory.EnumerateFiles(Path.Combine(dirWeb, "Features"), "*.cshtml",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (patronInline.IsMatch(File.ReadAllText(archivo)))
                    ofensores.Add(Path.GetRelativePath(dirWeb, archivo));
            }

            Assert.True(ofensores.Count == 0,
                "Scripts inline ejecutables (la CSP los bloquea; mover a wwwroot/js): "
                + string.Join(", ", ofensores));
        }

        private static string BuscarProyectoWeb()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (var i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
            {
                var candidato = Path.Combine(dir.FullName, "TiendaOnline");
                if (File.Exists(Path.Combine(candidato, "TiendaOnline.csproj")))
                    return candidato;
            }

            throw new InvalidOperationException("No se resolvió el directorio del proyecto Web desde bin.");
        }
    }
}
