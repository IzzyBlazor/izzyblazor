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
        builder.Services.AddIzzyBlazor(o => o.AppName = "{{ProjectName}}");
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

        // The app's database (Data/AppDbContext.cs). izzy describe database shows it; izzy set database changes it.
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
#if (ConfirmEmail)
                options.SignIn.RequireConfirmedAccount = true;
#else
                options.SignIn.RequireConfirmedAccount = false;
#endif
                // A long password and no rules about what's in it (NIST SP 800-63B). The password fields' hint and
                // their checks follow these (Components/Account/IdentityPasswordAttribute.cs).
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
#endif
#if (HasSignIn)

        // Behind a proxy (Fly, Cloudflare, a load balancer) the app sees the proxy's request, not the browser's: it
        // takes the scheme and address from X-Forwarded-Proto and X-Forwarded-For, so sign-in's redirect URIs stay https.
        // The lists are cleared because such a proxy isn't on this machine: keep the app reachable through the proxy alone.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });
#endif

        var app = builder.Build();
#if (HasSignIn)
        app.UseForwardedHeaders();
        // Authentication runs after the forwarded headers, so sign-in sees the browser's https scheme.
        app.UseAuthentication();
        app.UseAuthorization();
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
builder.Services.AddIzzyBlazor(o => o.AppName = "{{ProjectName}}");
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

// The app's database (Data/AppDbContext.cs). izzy describe database shows it; izzy set database changes it.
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
#if (ConfirmEmail)
        options.SignIn.RequireConfirmedAccount = true;
#else
        options.SignIn.RequireConfirmedAccount = false;
#endif
        // A long password and no rules about what's in it (NIST SP 800-63B). The password fields' hint and
        // their checks follow these (Components/Account/IdentityPasswordAttribute.cs).
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
#endif
#if (HasSignIn)

// Behind a proxy (Fly, Cloudflare, a load balancer) the app sees the proxy's request, not the browser's: it
// takes the scheme and address from X-Forwarded-Proto and X-Forwarded-For, so sign-in's redirect URIs stay https.
// The lists are cleared because such a proxy isn't on this machine: keep the app reachable through the proxy alone.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
#endif

var app = builder.Build();
#if (HasSignIn)
app.UseForwardedHeaders();
// Authentication runs after the forwarded headers, so sign-in sees the browser's https scheme.
app.UseAuthentication();
app.UseAuthorization();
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
