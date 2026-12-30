using IzzyBlazor;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers IzzyBlazor's services for a server app.</summary>
public static class IzzyBlazorServiceCollectionExtensions
{
    /// <summary>
    /// Adds IzzyBlazor's services: <see cref="ToastService"/>, plus the server pieces that use the
    /// request: toasts carried over a redirect (in a short-lived cookie) and AppSidebar's remembered
    /// collapsed state. In a WebAssembly (<c>.Client</c>) project, call <c>AddIzzyBlazorCore()</c> instead.
    /// <paramref name="configure"/> sets the app's <see cref="IzzyBlazorOptions"/>, such as its name for
    /// <see cref="AppTitle"/>.
    /// </summary>
    public static IServiceCollection AddIzzyBlazor(this IServiceCollection services, Action<IzzyBlazorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddIzzyBlazorCore(configure);
        services.AddHttpContextAccessor();

        // A static page's ids are counted, so they match between its renders (see IdGenerator).
        IdGenerator.Current ??= StaticRenderIds.Current;
        services.TryAddScoped<IToastCarrier, CookieToastCarrier>();
        services.TryAddScoped<IRequestCookies, HttpRequestCookies>();

        // In Development, two data views on a page with the same keys in the address are said in the log.
        services.TryAddScoped(sp => new SharedKeyCheck(sp.GetService<IHostEnvironment>()?.IsDevelopment() == true
            ? sp.GetService<ILoggerFactory>()?.CreateLogger("IzzyBlazor.QueryPrefix")
            : null));

        // A static page that fails after an ErrorGuard caught an exception renders again with the
        // guard's message (see ErrorGuardRerender).
        services.TryAddScoped<IErrorGuardReplay, HttpErrorGuardReplay>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExceptionHandler, ErrorGuardRerender>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDeveloperPageExceptionFilter, ErrorGuardRerender>());
        return services;
    }
}
