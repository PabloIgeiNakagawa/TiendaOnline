using System.Text.RegularExpressions;
using Xunit;

namespace TiendaOnline.Tests.Persistence
{
    /// <summary>
    /// El tema de marca (violeta + negro/blanco según modo) vive en
    /// wwwroot/css/theme.css y se carga en los tres layouts vía _Theme.
    /// Bootstrap compila el primary en componentes que no leen --bs-primary:
    /// theme.css los pisa y ningún CSS/vista/JS propio puede volver a clavar
    /// el azul original de Bootstrap.
    /// </summary>
    public class ReglaDeTemaTests
    {
        [Fact]
        public void Theme_TokensVioletaYOverridesDeBootstrap()
        {
            var dirWeb = BuscarProyectoWeb();
            var css = File.ReadAllText(Path.Combine(dirWeb, "wwwroot", "css", "theme.css"));

            Assert.Contains("--bs-primary: #7c3aed", css);
            Assert.Contains("--bs-primary-rgb: 124, 58, 237", css);
            Assert.Contains("[data-bs-theme=\"dark\"]", css);
            Assert.Contains("--bs-body-bg: #0b0a10", css);
            Assert.Contains("--bs-body-color: #f1eff7", css);

            foreach (var selector in new[]
            {
                ".btn-primary", ".btn-outline-primary", ".form-control:focus", ".form-select:focus",
                ".form-check-input:focus", ".form-check-input:checked", ".nav-pills", ".dropdown-menu",
                ".accordion", ".pagination", ".progress", ".list-group", ".table-primary", ".link-primary"
            })
            {
                Assert.Contains(selector, css);
            }
        }

        [Fact]
        public void Layouts_CarganElTemaViaPartialTheme()
        {
            var dirWeb = BuscarProyectoWeb();
            var theme = File.ReadAllText(Path.Combine(dirWeb, "Features", "Shared", "_Theme.cshtml"));
            Assert.Contains("~/css/theme.css", theme);

            foreach (var layout in new[] { "_TiendaLayout.cshtml", "_AdminLayout.cshtml", "_RepartidorLayout.cshtml" })
            {
                var contenido = File.ReadAllText(Path.Combine(dirWeb, "Features", "Shared", "Layouts", layout));
                Assert.Contains("<partial name=\"_Theme\"", contenido);
            }
        }

        [Fact]
        public void CssVistasYJsPropios_SinAzulViejoDeBootstrap()
        {
            var dirWeb = BuscarProyectoWeb();
            var ofensores = new List<string>();
            var patron = new Regex(
                "#0d6efd|#0a58ca|#0b5ed7|#86b7fe|#6ea8fe|rgba\\(13,\\s*110,\\s*253",
                RegexOptions.IgnoreCase);

            var rutas = new List<string>();
            rutas.AddRange(Directory.EnumerateFiles(Path.Combine(dirWeb, "wwwroot", "css"), "*.css",
                new EnumerationOptions { RecurseSubdirectories = false }));
            rutas.AddRange(Directory.EnumerateFiles(Path.Combine(dirWeb, "wwwroot", "js"), "*.js",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }));
            rutas.AddRange(Directory.EnumerateFiles(Path.Combine(dirWeb, "Features"), "*.cshtml",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }));

            foreach (var archivo in rutas)
            {
                if (patron.IsMatch(File.ReadAllText(archivo)))
                    ofensores.Add(Path.GetRelativePath(dirWeb, archivo));
            }

            Assert.True(ofensores.Count == 0,
                "Azul de Bootstrap hardcodeado (usar los tokens del tema): " + string.Join(", ", ofensores));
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
