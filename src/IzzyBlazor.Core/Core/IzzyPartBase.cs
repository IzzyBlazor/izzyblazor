using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>
/// The base of every IzzyBlazor component: it sets the app's defaults for the component
/// (<see cref="IzzyBlazorOptions.Defaults{TComponent}"/>) before the tag's parameters, which win over them.
/// Components with a root element of their own build on <see cref="IzzyComponentBase"/>; parts that draw through
/// their parent (columns, series, toolbar items) build on this directly.
/// </summary>
public abstract class IzzyPartBase : ComponentBase
{
    [Inject] private IServiceProvider PartServices { get; set; } = default!;

    private bool _defaultsSet;

    /// <inheritdoc />
    public override Task SetParametersAsync(ParameterView parameters)
    {
        if (!_defaultsSet)
        {
            _defaultsSet = true;
            (PartServices.GetService(typeof(IzzyBlazorOptions)) as IzzyBlazorOptions)?.ComponentDefaults.Apply(this);
        }
        return base.SetParametersAsync(parameters);
    }
}
