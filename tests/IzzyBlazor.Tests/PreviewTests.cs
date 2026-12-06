using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IzzyBlazor.Tests;

// Preview as a role through a real app on loopback: the headers the VS Code preview adds, and what the app does.
public sealed class PreviewTests : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("izzy-preview-").FullName;
    private WebApplication? _app;
    private HttpClient? _client;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        Directory.Delete(_root, recursive: true);
    }

    // An app whose sign-in is the X-Test-User header, with a page only admins may open.
    private async Task Start(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment,
            ContentRootPath = _root,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, HeaderSignIn>("Test", null);
        builder.Services.AddAuthorization();
        builder.Services.AddIzzyPreview();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseIzzyPreview();
        _app.UseAuthorization();
        _app.MapGet("/admin", (ClaimsPrincipal user) => user.Identity!.Name)
            .RequireAuthorization(new AuthorizeAttribute { Roles = "Admin" });
        _app.MapGet("/account", (ClaimsPrincipal user) => user.Identity!.Name).RequireAuthorization();
        await _app.StartAsync();

        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    private string Token => File.ReadAllText(Path.Combine(_root, IzzyPreview.TokenFile));

    private Task<HttpResponseMessage> Get(string path, string? previewAs = null, string? token = null, string? user = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (previewAs is not null)
        {
            request.Headers.Add(IzzyPreview.AsHeader, previewAs);
            request.Headers.Add(IzzyPreview.TokenHeader, token ?? Token);
        }

        if (user is not null)
        {
            request.Headers.Add("X-Test-User", user);
        }

        return _client!.SendAsync(request);
    }

    [Fact]
    public async Task A_role_opens_a_page_for_that_role()
    {
        await Start("Development");
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(Path.Combine(_root, IzzyPreview.TokenFile)));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/admin")).StatusCode);

        var response = await Get("/admin", "role:Admin");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Preview: Admin", await response.Content.ReadAsStringAsync());
        Assert.Equal("role:Admin", response.Headers.GetValues(IzzyPreview.AppliedHeader).Single());
    }

    [Fact]
    public async Task Signed_out_overrides_a_signed_in_user()
    {
        await Start("Development");
        Assert.Equal(HttpStatusCode.OK, (await Get("/account", user: "Ana")).StatusCode);
        // The challenge carries the confirmation too: a tool that doesn't follow it still sees the preview took.
        var challenged = await Get("/account", "signed-out", user: "Ana");
        Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
        Assert.Equal("signed-out", challenged.Headers.GetValues(IzzyPreview.AppliedHeader).Single());
    }

    [Fact]
    public async Task A_wrong_token_is_refused_with_the_reason()
    {
        await Start("Development");
        var response = await Get("/account", "role:Admin", token: "guess", user: "Ana");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            $"Preview refused: the {IzzyPreview.TokenHeader} header doesn't match this run's token ({IzzyPreview.TokenFile}).",
            (await response.Content.ReadAsStringAsync()).Trim());
    }

    [Fact]
    public async Task Outside_development_the_headers_change_nothing()
    {
        await Start("Production");
        Assert.False(File.Exists(Path.Combine(_root, IzzyPreview.TokenFile)));
        var response = await Get("/admin", "role:Admin", token: "anything");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Signs in the user the X-Test-User header names; no header, no user.
    private sealed class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers["X-Test-User"].ToString() is not { Length: > 0 } name)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
