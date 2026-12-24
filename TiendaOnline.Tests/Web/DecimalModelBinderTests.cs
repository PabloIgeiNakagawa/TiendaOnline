using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Primitives;
using TiendaOnline.ModelBinding;
using Xunit;

namespace TiendaOnline.Tests.Web
{
    public class DecimalModelBinderTests
    {
        [Theory]
        [InlineData("1234.56", "1234.56")]
        [InlineData("100.50", "100.50")]
        [InlineData("500", "500")]
        [InlineData("0.01", "0.01")]
        [InlineData("-10.5", "-10.5")]
        [InlineData("1200,75", "1200.75")]
        [InlineData("1.234,56", "1234.56")]
        [InlineData(" 99.9 ", "99.9")]
        public void TryParsear_FormatosValidos_LeeElNumero(string texto, string esperado)
        {
            Assert.True(DecimalModelBinder.TryParsear(texto, out var numero));
            Assert.Equal(decimal.Parse(esperado, CultureInfo.InvariantCulture), numero);
        }

        [Theory]
        [InlineData("abc")]
        [InlineData("12,34,56")]
        [InlineData("12.34.56")]
        [InlineData("1e3")]
        public void TryParsear_TextosInvalidos_DevuelveFalse(string texto)
        {
            Assert.False(DecimalModelBinder.TryParsear(texto, out _));
        }

        private static DefaultModelBindingContext CrearContexto(Type tipo, string? valor)
        {
            var metadata = new EmptyModelMetadataProvider().GetMetadataForType(tipo);
            var form = valor is null
                ? new FormCollection(new Dictionary<string, StringValues>())
                : new FormCollection(new Dictionary<string, StringValues> { ["Valor"] = valor });

            return new DefaultModelBindingContext
            {
                ModelMetadata = metadata,
                ModelName = "Valor",
                ValueProvider = new FormValueProvider(BindingSource.Form, form, CultureInfo.InvariantCulture),
                ModelState = new ModelStateDictionary()
            };
        }

        [Fact]
        public async Task BindModel_PuntoDecimal_ParseaInvariant()
        {
            var contexto = CrearContexto(typeof(decimal), "1234.56");
            var binder = new DecimalModelBinder(esNullable: false);

            await binder.BindModelAsync(contexto);

            Assert.True(contexto.Result.IsModelSet);
            Assert.Equal(1234.56m, contexto.Result.Model);
            Assert.Equal(0, contexto.ModelState.ErrorCount);
        }

        [Fact]
        public async Task BindModel_ComaDecimal_ParseaEsAr()
        {
            var contexto = CrearContexto(typeof(decimal?), "1200,75");
            var binder = new DecimalModelBinder(esNullable: true);

            await binder.BindModelAsync(contexto);

            Assert.True(contexto.Result.IsModelSet);
            Assert.Equal(1200.75m, contexto.Result.Model);
            Assert.Equal(0, contexto.ModelState.ErrorCount);
        }

        [Fact]
        public async Task BindModel_NullableVacio_QuedaNullSinError()
        {
            var contexto = CrearContexto(typeof(decimal?), "");
            var binder = new DecimalModelBinder(esNullable: true);

            await binder.BindModelAsync(contexto);

            Assert.True(contexto.Result.IsModelSet);
            Assert.Null(contexto.Result.Model);
            Assert.Equal(0, contexto.ModelState.ErrorCount);
        }

        [Fact]
        public async Task BindModel_NoNullableVacio_AgregaError()
        {
            var contexto = CrearContexto(typeof(decimal), "");
            var binder = new DecimalModelBinder(esNullable: false);

            await binder.BindModelAsync(contexto);

            Assert.True(contexto.Result.IsModelSet == false);
            Assert.False(contexto.ModelState.IsValid);
            Assert.True(contexto.ModelState.TryGetValue("Valor", out var entrada));
            Assert.NotEmpty(entrada!.Errors);
        }

        [Fact]
        public async Task BindModel_TextoInvalido_AgregaError()
        {
            var contexto = CrearContexto(typeof(decimal), "abc");
            var binder = new DecimalModelBinder(esNullable: false);

            await binder.BindModelAsync(contexto);

            Assert.True(contexto.Result.IsModelSet == false);
            Assert.False(contexto.ModelState.IsValid);
        }

        [Fact]
        public async Task BindModel_SinValorEnElProveedor_NoSeteaResultado()
        {
            var contexto = CrearContexto(typeof(decimal?), null);
            var binder = new DecimalModelBinder(esNullable: true);

            await binder.BindModelAsync(contexto);

            Assert.True(contexto.Result.IsModelSet == false);
            Assert.Equal(0, contexto.ModelState.ErrorCount);
        }
    }
}
