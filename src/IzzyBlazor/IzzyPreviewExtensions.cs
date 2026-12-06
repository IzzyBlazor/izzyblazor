using IzzyBlazor;
using IzzyBlazor.Preview;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>Registers preview as a role (<see cref="IzzyPreview"/>).</summary>
    public static class IzzyPreviewServiceCollectionExtensions
    {
        /// <summary>
        /// Adds preview as a role for an app without ASP.NET Core Identity accounts: every role, policy and persona
        /// runs as a made-up user. Call <c>app.UseIzzyPreview()</c> too. It works in Development only.
        /// </summary>
        public static IServiceCollection AddIzzyPreview(this IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);
            // The middleware reads the app's policies, so it needs authorization's services even in an app without them.
            services.AddAuthorizationCore();
            services.TryAddSingleton<PreviewToken>();
            services.TryAddScoped<IPreviewAccounts, NoPreviewAccounts>();
            return services;
        }

        /// <summary>
        /// Adds preview as a role for an app with ASP.NET Core Identity accounts of type <typeparamref name="TUser"/>:
        /// a role or persona with a matching account runs as that account, so pages that load the current user work.
        /// Call <c>app.UseIzzyPreview()</c> too. It works in Development only.
        /// </summary>
        public static IServiceCollection AddIzzyPreview<TUser>(this IServiceCollection services) where TUser : class
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddIzzyPreview();
            services.TryAddSingleton(new PreviewServiceList(services));
            services.Replace(ServiceDescriptor.Scoped<IPreviewAccounts, IdentityPreviewAccounts<TUser>>());
            return services;
        }
    }
}

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>Adds preview as a role (<see cref="IzzyPreview"/>) to the request pipeline.</summary>
    public static class IzzyPreviewApplicationBuilderExtensions
    {
        /// <summary>
        /// Runs each request that carries <see cref="IzzyPreview.AsHeader"/> as the role, policy holder, persona or
        /// signed-out visitor it names. Place it right after <c>app.UseAuthentication()</c> and before
        /// <c>app.UseAuthorization()</c>. It writes the run's token to <see cref="IzzyPreview.TokenFile"/>, and refuses
        /// a request with a 400 when its token is wrong, it came from another machine, what it names doesn't exist, or
        /// the page authenticates with its own scheme. A response it changed carries <see cref="IzzyPreview.AppliedHeader"/>.
        /// Outside Development it does nothing and logs a warning.
        /// </summary>
        public static IApplicationBuilder UseIzzyPreview(this IApplicationBuilder app)
        {
            ArgumentNullException.ThrowIfNull(app);
            var services = app.ApplicationServices;
            var environment = services.GetRequiredService<IWebHostEnvironment>();
            var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("IzzyBlazor.Preview");
            if (!environment.IsDevelopment())
            {
                logger.LogWarning("Preview as a role is off: it runs in Development only, and this is {Environment}.",
                    environment.EnvironmentName);
                return app;
            }

            var token = services.GetService<PreviewToken>()
                ?? throw new InvalidOperationException(
                    "UseIzzyPreview() needs its services: call builder.Services.AddIzzyPreview() first.");
            var tokenFile = Path.Combine(environment.ContentRootPath, IzzyPreview.TokenFile);
            try
            {
                token.Write(environment.ContentRootPath);
                logger.LogInformation("Preview as a role is on; its token is in {TokenFile}.", IzzyPreview.TokenFile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The preview still works for a caller that set IZZY_PREVIEW_TOKEN itself.
                logger.LogWarning(e,
                    "Preview as a role is on, but its token couldn't be written to {TokenFile}, so izzy audit --as and the VS Code preview's Retry can't read it. Set {Variable} to give them the token.",
                    tokenFile, IzzyPreview.TokenEnvironmentVariable);
            }

            return app.UseMiddleware<PreviewMiddleware>();
        }
    }
}
