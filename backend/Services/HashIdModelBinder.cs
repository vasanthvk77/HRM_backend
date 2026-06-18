using Microsoft.AspNetCore.Mvc.ModelBinding;
using backend.Services;

namespace backend.Services;

/// <summary>
/// A "Clever" Model Binder for route parameters like {id}.
/// It decodes the HashId string in the URL directly into an integer for the Controller.
/// </summary>
public class HashIdModelBinder : IModelBinder
{
    private readonly IHashIdService _hashIdService;

    public HashIdModelBinder(IHashIdService hashIdService)
    {
        _hashIdService = hashIdService;
    }

    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var value = bindingContext.ValueProvider.GetValue(bindingContext.ModelName).FirstValue;
        if (string.IsNullOrEmpty(value))
        {
            if (bindingContext.ModelType == typeof(int?))
                bindingContext.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        var decoded = _hashIdService.Decode(value);
        if (decoded > 0)
        {
            bindingContext.Result = ModelBindingResult.Success(decoded);
        }
        else
        {
            // If it's already an int (unlikely if URL is hashed), try to handle it
            if (int.TryParse(value, out var id))
                bindingContext.Result = ModelBindingResult.Success(id);
        }

        return Task.CompletedTask;
    }
}

public class HashIdModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var modelType = context.Metadata.ModelType;
        var name = context.Metadata.Name;
        if ((modelType == typeof(int) || modelType == typeof(int?)) && !string.IsNullOrEmpty(name) && (name == "id" || name.EndsWith("Id")))
        {
            return new HashIdModelBinder(context.Services.GetRequiredService<IHashIdService>());
        }
        return null;
    }
}
