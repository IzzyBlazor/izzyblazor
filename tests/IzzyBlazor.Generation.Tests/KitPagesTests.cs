using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// A kit's pages on a database that answers later, as PostgreSQL and SQL Server do: SQLite's calls finish at once, which
/// hides a page drawn before its data is loaded, and two parts of a page querying one DbContext at the same time. Every
/// query here yields first (no delay, so each run is the same), and each page is opened once, logged in. When this fails,
/// draw the page once it's loaded (<c>@if (!_loaded) { return; }</c>), or read in a scope of its own what loads beside the
/// page: a layout, a dialog, a second list.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed partial class KitPagesTests : IDisposable
{
    readonly string _work = RealPath(Directory.CreateTempSubdirectory("izzy-kit-pages-").FullName);
    readonly ConcurrentQueue<string> _log = new();

    static string RealPath(string path) => OperatingSystem.IsMacOS() && path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;

    // The kits' own pages and, in them, those of the users, roles, audit log, notes, notifications and help center templates.
    [AccountTheory]
    [InlineData("helpdesk", "ada@example.com", 30)]
    [InlineData("requests", "ada@example.com", 20)]
    [InlineData("crm", "jamie@example.com", 25)]
    public async Task Every_page_opens_on_a_database_that_answers_later(string kit, string email, int atLeast)
    {
        Environment.SetEnvironmentVariable("SkipAssetBuild", "true");
        Izzy(_work, "new", "kit", kit, "-n", "Acme", "--no-restore");
        var app = Path.Combine(_work, "Acme");
        ProjectBuild.PointAtRepo(app);
        File.WriteAllText(Path.Combine(app, "LaterQueries.cs"), """
            using System.Data.Common;
            using Microsoft.EntityFrameworkCore.Diagnostics;
            public sealed class LaterQueries : DbCommandInterceptor
            {
                public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
                {
                    await Task.Yield();
                    return result;
                }
            }
            """);
        var program = File.ReadAllText(Path.Combine(app, "Program.cs"));
        const string build = "var app = builder.Build();";
        Assert.Contains(build, program);
        File.WriteAllText(Path.Combine(app, "Program.cs"), program.Replace(build, $"builder.Services.ConfigureDbContext<ApplicationDbContext>(options => options.AddInterceptors(new LaterQueries()));\n{build}"));
        // The CRM kit makes its database as it starts. This builds the others.
        if (kit == "crm") await ProjectBuild.BuildAsync(app, kit);
        else Izzy(app, "database", "update");

        using var process = Run(app, out var url);
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(30) };
            await LogInAsync(http, process, email);

            // Each route once: those with no parameters, then a record's from the first link to one.
            var routes = Directory.EnumerateFiles(Path.Combine(app, "Components"), "*.razor", SearchOption.AllDirectories)
                .SelectMany(file => PageRoute().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value))
                .Where(route => !route.StartsWith("/Account/", StringComparison.OrdinalIgnoreCase)).Distinct().Order(StringComparer.Ordinal).ToList();
            var queue = new Queue<string>(routes.Where(route => !route.Contains('{')));
            var left = routes.Where(route => route.Contains('{')).ToDictionary(route => route, route => new Regex("^" + string.Join('/', route.Split('/')
                .Select(part => !part.Contains('{') ? Regex.Escape(part) : part.Contains(":int") || part.Contains(":long") ? @"\d+" : "[^/]+")) + "$", RegexOptions.IgnoreCase));
            var dialogs = new HashSet<string>();
            var failed = new List<string>();
            var opened = 0;
            while (queue.TryDequeue(out var page))
            {
                _log.Clear();
                using var response = await http.GetAsync(page);
                var html = await response.Content.ReadAsStringAsync();
                if ((int)response.StatusCode >= 500 || _log.FirstOrDefault(line => line.Contains("Exception: ", StringComparison.Ordinal)) is not null)
                    failed.Add($"{page}: {(int)response.StatusCode} {_log.FirstOrDefault(line => line.Contains("Exception: ", StringComparison.Ordinal))?.Trim()} {_log.FirstOrDefault(line => line.Contains("at Acme.", StringComparison.Ordinal))?.Trim()}");
                else if (response.StatusCode == HttpStatusCode.OK) opened++;
                foreach (Match link in Link().Matches(html))
                {
                    var address = "/" + WebUtility.HtmlDecode(link.Groups[1].Value).Replace(url, "", StringComparison.Ordinal).TrimStart('/');
                    // A list's dialogs load beside its grid.
                    if (Dialog().Match(address) is { Success: true } dialog && dialogs.Add(address.Split('?')[0] + dialog.Value)) queue.Enqueue(address);
                    else if (left.FirstOrDefault(route => route.Value.IsMatch(address)).Key is { } route && left.Remove(route)) queue.Enqueue(address);
                }
            }
            Assert.True(failed.Count == 0, string.Join('\n', failed));
            Assert.True(opened >= atLeast, $"Only {opened} pages opened: the login or the links changed.");
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
    }

    void Izzy(string folder, params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), folder, output, error, proRoot: ProjectBuild.PrivateCatalog, access: ItemTier.Pro).Run(args);
        Assert.True(exit == 0, output.ToString() + error);
    }

    Process Run(string app, out string url)
    {
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            url = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}";
        }
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = app, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { Path.Combine(app, "bin", "Debug", "net10.0", "Acme.dll"), "--urls", url }) start.ArgumentList.Add(arg);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, line) => { if (line.Data is { } text) _log.Enqueue(text); };
        process.ErrorDataReceived += (_, line) => { if (line.Data is { } text) _log.Enqueue(text); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    async Task LogInAsync(HttpClient http, Process process, string email)
    {
        string? page = null;
        for (var tries = 0; page is null && tries < 120 && !process.HasExited; tries++)
        {
            try { page = await http.GetStringAsync("/Account/Login"); }
            catch (HttpRequestException) { await Task.Delay(500); }
        }
        Assert.True(page is not null, "The app didn't start:\n" + string.Join('\n', _log.TakeLast(30)));
        var token = Token().Match(page);
        Assert.True(token.Success, "The login page has no form:\n" + string.Join('\n', _log.TakeLast(30)));
        using var answer = await http.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token.Groups[1].Value, ["_handler"] = "login", ["Input.Email"] = email, ["Input.Password"] = "Password123!",
        }));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
    }

    [GeneratedRegex("^@page \"([^\"]+)\"", RegexOptions.Multiline)] private static partial Regex PageRoute();
    [GeneratedRegex("href=\"([^\"#]+)\"")] private static partial Regex Link();
    [GeneratedRegex("[?&]dialog=[^&]+")] private static partial Regex Dialog();
    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")] private static partial Regex Token();

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
