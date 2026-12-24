using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace TiendaOnline.ModelBinding
{
    /// <summary>
    /// Registra el binder de decimales para todo el MVC (form, query y route):
    /// cualquier propiedad o parámetro decimal/decimal? pasa por DecimalModelBinder.
    /// </summary>
    public class DecimalModelBinderProvider : IModelBinderProvider
    {
        public IModelBinder? GetBinder(ModelBinderProviderContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            if (context.Metadata.ModelType == typeof(decimal))
                return new DecimalModelBinder(esNullable: false);

            if (context.Metadata.ModelType == typeof(decimal?))
                return new DecimalModelBinder(esNullable: true);

            return null;
        }
    }
}
