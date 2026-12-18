#if (IndividualLocalAuth)
#if (UseServer)
using Microsoft.AspNetCore.Components.Authorization;
#endif
using Microsoft.AspNetCore.Identity;
#endif
#if (HasDatabase)
using Microsoft.EntityFrameworkCore;
#endif
#if (HasSignIn)
using Microsoft.AspNetCore.HttpOverrides;
#endif
#if (EmailLogin)
using System.Threading.RateLimiting;
#endif
using {{RootNamespace}};
using {{RootNamespace}}.Components;
#if (IndividualLocalAuth)
using {{RootNamespace}}.Components.Account;
#endif
#if (HasDatabase)
using {{RootNamespace}}.Data;
#endif
#if (UseProgramMain)

namespace {{RootNamespace}};

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddIzzyBlazor(o =>
        {
            o.AppName = "{{ProjectName}}";
            AppDefaults.Set(o);
        });
#if (UseServer && UseWebAssembly && IndividualLocalAuth)
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents()
            .AddInteractiveWebAssemblyComponents()
            .AddAuthenticationStateSerialization();
#elif (UseServer && UseWebAssembly)
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents()
            .AddInteractiveWebAssemblyComponents();
#elif (UseServer)
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();
#elif (UseWebAssembly && IndividualLocalAuth)
        builder.Services.AddRazorComponents()
            .AddInteractiveWebAssemblyComponents()
            .AddAuthenticationStateSerialization();
#elif (UseWebAssembly)
        builder.Services.AddRazorComponents()
            .AddInteractiveWebAssemblyComponents();
#else
        builder.Services.AddRazorComponents();
#endif
#if (AppDb)

        // The app's database (Data/AppDbContext.cs). izzy database shows it; izzy database set changes it.
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
        builder.Services.AddDbContext<AppDbContext>(options =>
#if (DbSqlServer)
            options.UseSqlServer(connectionString));
#elif (DbPostgres)
            options.UseNpgsql(connectionString));
#else
            options.UseSqlite(connectionString));
#endif
#endif
#if (IndividualLocalAuth)

        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<IdentityRedirectManager>();
#if (UseServer)
        builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
#endif

        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdentityConstants.ApplicationScheme;
                options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies();
#if (!UseServer)
        builder.Services.AddAuthorization();
#endif

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
#if (DbSqlServer)
            options.UseSqlServer(connectionString));
#elif (DbPostgres)
            options.UseNpgsql(connectionString));
#else
            options.UseSqlite(connectionString));
#endif
        builder.Services.AddDatabaseDeveloperPageExceptionFilter();

        builder.Services.AddIdentityCore<ApplicationUser>(options =>
            {
#if (ConfirmBeforeSignIn)
                options.SignIn.RequireConfirmedAccount = true;
#else
                options.SignIn.RequireConfirmedAccount = false;
#endif
#if (Passwords)
                // A long password and no rules about what's in it (NIST SP 800-63B). The password fields' hint and
                // their checks follow these (Components/Account/IdentityPasswordAttribute.cs).
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;
#endif
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            })
            .AddRoles<IdentityRole>()
            // Your name in your login, for the account menu.
            .AddClaimsPrincipalFactory<NameClaimsPrincipalFactory>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
#if (EmailLogin)

        // Log in with a link or code sent to the address, with no passwords (Components/Account/SignInLinks.cs).
        // The emails go through the sender above. The login pages take 30 requests a minute from an IP address: the
        // client's, from X-Forwarded-For, which only a proxy in front of the app should set.
        builder.Services.AddSingleton<ISignInEmailSender>(services => (ISignInEmailSender)services.GetRequiredService<IEmailSender<ApplicationUser>>());
        builder.Services.AddScoped<SignInLinks>();
        builder.Services.AddSingleton<SignInGuard>();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(SignInLinks.RateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
        });
#endif
#endif
#if (HasSignIn)

        // Behind a proxy (Fly, Cloudflare, a load balancer) the app sees the proxy's request, not the browser's: it
        // takes the scheme and address from X-Forwarded-Proto and X-Forwarded-For, so the login's redirect URIs stay https.
        // The lists are cleared because such a proxy isn't on this machine: keep the app reachable through the proxy alone.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        // Development only: the VS Code preview and izzy audit --as show the app as a role or signed out (izzy preview).
#if (IndividualLocalAuth)
        builder.Services.AddIzzyPreview<ApplicationUser>();
#else
        builder.Services.AddIzzyPreview();
#endif
#endif

        var app = builder.Build();
#if (HasSignIn)
        app.UseForwardedHeaders();
        // Authentication runs after the forwarded headers, so the login sees the browser's https scheme.
        app.UseAuthentication();
        app.UseIzzyPreview();
        app.UseAuthorization();
#if (EmailLogin)
        app.UseRateLimiter();
#endif
#endif

        // Configure the HTTP request pipeline.
#if (UseWebAssembly || IndividualLocalAuth)
        if (app.Environment.IsDevelopment())
        {
#if (UseWebAssembly)
            app.UseWebAssemblyDebugging();
#endif
#if (IndividualLocalAuth)
            app.UseMigrationsEndPoint();
#endif
        }
        else
#else
        if (!app.Environment.IsDevelopment())
#endif
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
#if (HasHttpsProfile)
            // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
            app.UseHsts();
#endif
        }
        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
#if (HasHttpsProfile)
        app.UseHttpsRedirection();

#endif
        app.UseAntiforgery();

        app.MapStaticAssets();
#if (UseServer && UseWebAssembly)
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof({{RootNamespace}}.Client._Imports).Assembly);
#elif (UseServer)
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();
#elif (UseWebAssembly)
        app.MapRazorComponents<App>()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof({{RootNamespace}}.Client._Imports).Assembly);
#else
        app.MapRazorComponents<App>();
#endif
#if (IndividualLocalAuth)

        // Add additional endpoints required by the Identity /Account Razor components.
        app.MapAdditionalIdentityEndpoints();
#endif

        app.Run();
    }
}
#else

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddIzzyBlazor(o =>
{
    o.AppName = "{{ProjectName}}";
    AppDefaults.Set(o);
});
#if (UseServer && UseWebAssembly && IndividualLocalAuth)
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents()
    .AddAuthenticationStateSerialization();
#elif (UseServer && UseWebAssembly)
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();
#elif (UseServer)
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
#elif (UseWebAssembly && IndividualLocalAuth)
builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents()
    .AddAuthenticationStateSerialization();
#elif (UseWebAssembly)
builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();
#else
builder.Services.AddRazorComponents();
#endif
#if (AppDb)

// The app's database (Data/AppDbContext.cs). izzy database shows it; izzy database set changes it.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<AppDbContext>(options =>
#if (DbSqlServer)
    options.UseSqlServer(connectionString));
#elif (DbPostgres)
    options.UseNpgsql(connectionString));
#else
    options.UseSqlite(connectionString));
#endif
#endif
#if (IndividualLocalAuth)

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
#if (UseServer)
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
#endif

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();
#if (!UseServer)
builder.Services.AddAuthorization();
#endif

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
#if (DbSqlServer)
    options.UseSqlServer(connectionString));
#elif (DbPostgres)
    options.UseNpgsql(connectionString));
#else
    options.UseSqlite(connectionString));
#endif
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
#if (ConfirmBeforeSignIn)
        options.SignIn.RequireConfirmedAccount = true;
#else
        options.SignIn.RequireConfirmedAccount = false;
#endif
#if (Passwords)
        // A long password and no rules about what's in it (NIST SP 800-63B). The password fields' hint and
        // their checks follow these (Components/Account/IdentityPasswordAttribute.cs).
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;
#endif
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
    })
    .AddRoles<IdentityRole>()
    // Your name in your login, for the account menu.
    .AddClaimsPrincipalFactory<NameClaimsPrincipalFactory>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
#if (EmailLogin)

// Log in with a link or code sent to the address, with no passwords (Components/Account/SignInLinks.cs).
// The emails go through the sender above. The login pages take 30 requests a minute from an IP address: the
// client's, from X-Forwarded-For, which only a proxy in front of the app should set.
builder.Services.AddSingleton<ISignInEmailSender>(services => (ISignInEmailSender)services.GetRequiredService<IEmailSender<ApplicationUser>>());
builder.Services.AddScoped<SignInLinks>();
builder.Services.AddSingleton<SignInGuard>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(SignInLinks.RateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});
#endif
#endif
#if (HasSignIn)

// Behind a proxy (Fly, Cloudflare, a load balancer) the app sees the proxy's request, not the browser's: it
// takes the scheme and address from X-Forwarded-Proto and X-Forwarded-For, so the login's redirect URIs stay https.
// The lists are cleared because such a proxy isn't on this machine: keep the app reachable through the proxy alone.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Development only: the VS Code preview and izzy audit --as show the app as a role or signed out (izzy preview).
#if (IndividualLocalAuth)
builder.Services.AddIzzyPreview<ApplicationUser>();
#else
builder.Services.AddIzzyPreview();
#endif
#endif

var app = builder.Build();
#if (HasSignIn)
app.UseForwardedHeaders();
// Authentication runs after the forwarded headers, so the login sees the browser's https scheme.
app.UseAuthentication();
app.UseIzzyPreview();
app.UseAuthorization();
#if (EmailLogin)
app.UseRateLimiter();
#endif
#endif

// Configure the HTTP request pipeline.
#if (UseWebAssembly || IndividualLocalAuth)
if (app.Environment.IsDevelopment())
{
#if (UseWebAssembly)
    app.UseWebAssemblyDebugging();
#endif
#if (IndividualLocalAuth)
    app.UseMigrationsEndPoint();
#endif
}
else
#else
if (!app.Environment.IsDevelopment())
#endif
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
#if (HasHttpsProfile)
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
#endif
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
#if (HasHttpsProfile)
app.UseHttpsRedirection();

#endif
app.UseAntiforgery();

app.MapStaticAssets();
#if (UseServer && UseWebAssembly)
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof({{RootNamespace}}.Client._Imports).Assembly);
#elif (UseServer)
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
#elif (UseWebAssembly)
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof({{RootNamespace}}.Client._Imports).Assembly);
#else
app.MapRazorComponents<App>();
#endif
#if (IndividualLocalAuth)

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();
#endif

app.Run();
#endif
