using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace TiendaOnline.ModelBinding
{
    /// <summary>
    /// Binder de decimal/decimal?: los &lt;input type="number"&gt; del navegador
    /// mandan punto decimal (invariant) aunque la cultura global del server sea
    /// es-AR, donde el punto es separador de miles y "500.00" se leería como 50000.
    /// Se parsea invariant cuando el texto no trae coma y es-AR (coma decimal) como
    /// fallback, igual que el patrón de aceptar ambos formatos del panel de envíos.
    /// </summary>
    public class DecimalModelBinder : IModelBinder
    {
        private readonly bool _esNullable;

        public DecimalModelBinder(bool esNullable)
        {
            _esNullable = esNullable;
        }

        public Task BindModelAsync(ModelBindingContext bindingContext)
        {
            ArgumentNullException.ThrowIfNull(bindingContext);

            var valueProviderResult = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
            if (valueProviderResult == ValueProviderResult.None)
                return Task.CompletedTask;

            bindingContext.ModelState.SetModelValue(bindingContext.ModelName, valueProviderResult);
            var texto = valueProviderResult.FirstValue?.Trim();

            if (string.IsNullOrEmpty(texto))
            {
                if (_esNullable)
                {
                    bindingContext.Result = ModelBindingResult.Success(null);
                }
                else
                {
                    bindingContext.ModelState.TryAddModelError(
                        bindingContext.ModelName,
                        bindingContext.ModelMetadata.ModelBindingMessageProvider.AttemptedValueIsInvalidAccessor(
                            valueProviderResult.FirstValue ?? string.Empty, bindingContext.ModelName));
                    bindingContext.Result = ModelBindingResult.Failed();
                }
                return Task.CompletedTask;
            }

            if (TryParsear(texto, out var numero))
            {
                bindingContext.Result = ModelBindingResult.Success(numero);
                return Task.CompletedTask;
            }

            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                bindingContext.ModelMetadata.ModelBindingMessageProvider.AttemptedValueIsInvalidAccessor(
                    texto, bindingContext.ModelName));
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Sin coma: formato invariant (punto decimal, el que emiten los
        /// type="number"). Con coma: es-AR (coma decimal y punto de miles).
        /// </summary>
        public static bool TryParsear(string texto, out decimal numero)
        {
            var cultura = texto.Contains(',')
                ? CultureInfo.GetCultureInfo("es-AR")
                : CultureInfo.InvariantCulture;

            return decimal.TryParse(texto, NumberStyles.Number, cultura, out numero);
        }
    }
}
