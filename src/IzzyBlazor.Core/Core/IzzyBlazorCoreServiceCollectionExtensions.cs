using IzzyBlazor;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers IzzyBlazor.Core's services.</summary>
public static class IzzyBlazorCoreServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services that work in any render mode: <see cref="ToastService"/>, <see cref="Announcer"/> and <see cref="DialogService"/>. Call this in a
    /// WebAssembly (<c>.Client</c>) project; server projects call <c>AddIzzyBlazor()</c>, which
    /// includes it. Components that need no services work without either. <paramref name="configure"/> sets the
    /// app's <see cref="IzzyBlazorOptions"/>, such as its name for <see cref="AppTitle"/>: give a .Client
    /// project the same values as the server.
    /// </summary>
    public static IServiceCollection AddIzzyBlazorCore(this IServiceCollection services, Action<IzzyBlazorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // One options object, whichever of AddIzzyBlazor and AddIzzyBlazorCore set it, however many times.
        var options = services.FirstOrDefault(d => d.ServiceType == typeof(IzzyBlazorOptions))?.ImplementationInstance as IzzyBlazorOptions;
        if (options is null)
        {
            options = new IzzyBlazorOptions();
            services.AddSingleton(options);
        }
        configure?.Invoke(options);
        if (!services.Any(d => d.ServiceType == typeof(ToastService)))
        {
            services.AddScoped<ToastService>();
        }

        if (!services.Any(d => d.ServiceType == typeof(Announcer)))
        {
            services.AddScoped<Announcer>();
        }

        if (!services.Any(d => d.ServiceType == typeof(DialogService)))
        {
            services.AddScoped<DialogService>();
        }

        if (!services.Any(d => d.ServiceType == typeof(StyleNonce)))
        {
            services.AddScoped<StyleNonce>();
        }

        // Toolbar parts outside their component (DataGridSearch For="orders" in a tile's header).
        if (!services.Any(d => d.ServiceType == typeof(PartLinks)))
        {
            services.AddScoped<PartLinks>();
        }

        return services;
    }
}
