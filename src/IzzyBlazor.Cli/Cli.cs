using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// The izzy commands. Exit codes: 0 done, 1 an error, 2 files exist with other content (nothing written), 3 a Pro
/// item or choice, 4 an item that comes with a free account, 5 an audit with findings under <c>--fail-on</c>, 6 changes
/// that aren't the ones <c>--expect</c> names (nothing written).
/// </summary>
/// <param name="catalogRoot">The free catalog folder.</param>
/// <param name="workingDirectory">Where relative paths start and the project is looked for.</param>
/// <param name="output">Results.</param>
/// <param name="error">Errors and warnings.</param>
/// <param name="proRoot">The private catalog, with the account items' files and the Pro items (IZZY_PRO_CATALOG); null for the public catalog only.</param>
/// <param name="access">What the private catalog holds: all of it, or an account's copy.</param>
/// <param name="releases">The releases on nuget.org, for izzy upgrade.</param>
/// <param name="account">This machine's IzzyBlazor account, whose copy of the catalog is used when <paramref name="proRoot"/> is null.</param>
/// <param name="userSecrets">The user secrets folder izzy database set writes in (a test's); null for this machine's.</param>
sealed partial class Cli(string catalogRoot, string workingDirectory, TextWriter output, TextWriter error, string? proRoot = null, ItemTier access = ItemTier.Pro, AccountSession? account = null, TextReader? input = null, Releases? releases = null, string? userSecrets = null)
{
    static string Help => Commands.Help;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // What --stdin gives, read as UTF-8 from the bytes themselves, so a console left on another code page
    // (Console.InputEncoding can fail to set) doesn't turn a page's · into two characters.
    string ReadStdin() => input?.ReadToEnd() ?? new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)).ReadToEnd();

    public int Run(string[] arguments)
    {
        // In an app that pins izzy as a local tool, the commands izzy names are written as the app runs them.
        _data = output;
        // The dotnet ef lines izzy prints run from here.
        Database.RunFrom.Value = workingDirectory;
        if (ToolManifest.Lists(workingDirectory)) (output, error) = (new LocalToolWriter(output), new LocalToolWriter(error));
        try
        {
            var args = Args.Parse(arguments);
            if (args.Words.Count == 0)
            {
                if (args.Options.FindIndex(o => o.Name is not ("help" or "version")) is var unknown and >= 0)
                    throw new UsageException($"izzy has no option --{args.Options[unknown].Name} before a command. izzy --help lists the commands.");
                if (args.Has("version")) output.WriteLine(Generator.IzzyBlazorVersion);
                else output.Write(Help.ReplaceLineEndings("\n") + "\n");
                return 0;
            }
            // izzy help add crud, izzy add crud --help: that command's usage and what it does.
            // izzy add crud --help --json: the command's settings as JSON Schema, from the app when --project is given.
            if (args.Words[0] != "help" && args.Has("help") && args.Has("json") && Schema(args) is { } schema) return schema;
            if (args.Words[0] == "help" || args.Switch("help"))
            {
                var topic = string.Join(' ', args.Words[0] == "help" ? args.Words.Skip(1) : args.Words);
                if (topic.Length == 0)
                {
                    output.Write(Help.ReplaceLineEndings("\n") + "\n");
                    return 0;
                }
                // izzy auth add google --help: the longest command the words start with.
                var words = (args.Words[0] == "help" ? args.Words.Skip(1) : args.Words).ToList();
                // izzy help check: what the old command is now.
                if (Removed(words) is { } moved) throw moved;
                var help = Enumerable.Range(1, words.Count).Reverse().Select(n => Commands.HelpFor(string.Join(' ', words.Take(n)))).FirstOrDefault(h => h is not null)
                    ?? throw new UsageException($"No command is named \"{topic}\". izzy --help lists them.");
                output.Write(help.ReplaceLineEndings("\n") + "\n");
                return 0;
            }
            // Only a command that generates may call the account service (to renew the login, or for the
            // templates after an update).
            _generates = args.Words[0] is "add" or "new" || (IsGroup(args.Words[0]) && args.Words.Count > 1 && args.Words[1] == "add");
            return args.Words[0] switch
            {
                "list" => List(args),
                "show" => Describe(args),
                "add" => Add(args),
                "inspect" => Inspect(args),
                "set" => Set(args),
                "routes" => Routes(args),
                var group when IsGroup(group) => Group(args),
                "wrap" => Wrap(args),
                "unwrap" => Unwrap(args),
                "extract" => Extract(args),
                "doctor" => Doctor(args),
                "theme" => Theme(args),
                "new" => New(args),
                "init" => Init(args),
                "upgrade" => Upgrade(args),
                "update" or "check" or "describe" or "rename" or "remove" => throw Removed(args.Words)!,
                "audit" => AuditPages(args),
                "agent" => Agent(args),
                "mcp" => Mcp(args),
                "bundle" => Bundle(args),
                "login" => Login(args),
                "logout" => Account(args, "izzy logout").Logout(output),
                "account" => Account(args, "izzy account [--json]", "json").Status(output, args.Switch("json")),
                "feedback" => Feedback(args),
                "capabilities" => Capabilities(args),
                var other => throw new UsageException($"Unknown command \"{other}\". Commands: new, add, set, list, show, inspect, routes, wrap, unwrap, extract, init, app, database, auth, policy, user, email, color, preview, upgrade, audit, agent, mcp, doctor, theme, capabilities, login, logout, account, feedback, help. izzy --help says what each does."),
            };
        }
        catch (PreviewChangedException e)
        {
            error.WriteLine(e.Message);
            return 6;
        }
        catch (ProRequiredException e)
        {
            error.WriteLine($"{e.Message} {(e.Choice ? "Pro choices come" : "Pro items come")} with IzzyBlazor Pro.{(account is { SignedIn: false } ? " If your account has Pro, run izzy login." : "")}");
            return 3;
        }
        catch (AccountRequiredException e)
        {
            // Logged in, the templates weren't to be had, and why was said: not that an account is needed.
            if (account is not { CatalogMissing: true }) error.WriteLine(account is { SignedIn: false } ? $"{e.Message} Run izzy login." : e.Message);
            return 4;
        }
        catch (Exception e) when (e is GenerationException or UsageException)
        {
            error.WriteLine(e.Message);
            return 1;
        }
        catch (Exception e) when (e is System.Xml.XmlException or JsonException)
        {
            // A project file or a settings file of the app's that doesn't parse: say which problem, not a stack trace.
            error.WriteLine($"A file izzy reads in this app isn't valid: {e.Message} Fix it, then run izzy again.");
            return 1;
        }
    }

    bool _generates;

    // A command izzy no longer has, and what to type now; null for any other.
    static UsageException? Removed(IReadOnlyList<string> words) => words.FirstOrDefault() switch
    {
        // izzy check database: the group's own check.
        "check" when words.Count > 1 && Commands.HelpFor($"{words[1]} check") is not null => new UsageException($"izzy check {words[1]} is izzy {words[1]} check now."),
        "update" or "check" => new UsageException($"izzy {words[0]} is izzy upgrade now: it {(words[0] == "check" ? "lists where the app uses what a release renamed or removed" : "shows the move, and --apply makes it, the app's izzy too")}. The izzy on this machine updates with dotnet tool update -g IzzyBlazor.Cli --prerelease."),
        "describe" => words.Count > 1 ? Described(words[1].ToLowerInvariant(), words.ElementAtOrDefault(2)) : new UsageException("izzy show <kind> <id> shows a starter, kit, block or component; a service shows itself: izzy app, izzy database, izzy auth, izzy email."),
        "rename" or "remove" => new UsageException($"The app's own colors are izzy color's: izzy color {words[0]} <name>."),
        _ => null,
    };

    // Where data goes (JSON, a file's text): the output as it was given, with nothing renamed in it.
    TextWriter _data = TextWriter.Null;

    Catalog Catalog => field ??= proRoot is null && account?.Catalog(error, _generates) is { } copy
        ? Catalog.Load(catalogRoot, copy, account.Plan == ItemTier.Pro ? ItemTier.Pro : ItemTier.Account)
        : Catalog.Load(catalogRoot, proRoot, access);

    // izzy bundle <file>: an account's copy of the private catalog as a zip, for the release workflow to send to
    // the account service. Not in the help: it needs the private catalog, which only IzzyBlazor's own builds have.
    int Bundle(Args args)
    {
        Words(args, 2, "izzy bundle <file> [--pro]");
        var pro = args.Switch("pro");
        NoSettings(args);
        if (proRoot is null) throw new UsageException("izzy bundle needs the private catalog (IZZY_PRO_CATALOG).");
        var file = Path.GetFullPath(args.Words[1], workingDirectory);
        File.WriteAllBytes(file, AccountBundle.Export(catalogRoot, proRoot, pro ? ItemTier.Pro : ItemTier.Account));
        output.WriteLine($"Wrote {file}.");
        return 0;
    }

    // izzy agent: the skill and the MCP settings, in the app's folder (the solution's, as izzy init --mcp).
    int Agent(Args args)
    {
        Words(args, 1, "izzy agent [--project <path>] [--dry-run]");
        var project = ProjectInfo.FromProject(FindProject(args.Take("project")));
        var dryRun = args.Switch("dry-run");
        NoSettings(args);
        AgentFiles.Write(project.Directory!, dryRun, output, error);
        output.Write(AgentFiles.Others.ReplaceLineEndings("\n") + "\n");
        return 0;
    }

    // izzy mcp: the commands as tools over this process's input and output, until the client closes it.
    // Each call is a new Cli, so a login made while the server runs is seen by the next call.
    int Mcp(Args args)
    {
        Words(args, 1, "izzy mcp");
        NoSettings(args);
        var tools = BuildTools();
        var transport = new ModelContextProtocol.Server.StdioServerTransport("izzy");
        var server = tools.Server(transport, Generator.IzzyBlazorVersion);
        try
        {
            server.RunAsync().GetAwaiter().GetResult();
        }
        finally
        {
            // The client closed the input: a command still writing finishes first.
            tools.Finish();
            server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            transport.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        return 0;
    }

    /// <summary>The tools of izzy mcp over this catalog, folder and account.</summary>
    internal BuildTools BuildTools() => new(
        arguments =>
        {
            var o = new StringWriter();
            var e = new StringWriter();
            var exit = arguments is ["mcp", ..] ? 1 : new Cli(catalogRoot, workingDirectory, o, e, proRoot, access, account, userSecrets: userSecrets).Run(arguments);
            return (exit, o.ToString(), e.ToString());
        },
        // The private catalog on this machine (IzzyBlazor's own builds) stands for a login.
        () => proRoot is not null || account is null || account.SignedIn);

    // izzy audit https://localhost:5001/orders: the page in a browser on this machine, checked with axe-core.
    int AuditPages(Args args)
    {
        const string usage = "izzy audit <url> [--site] [--urls <file>] [--max-pages 500] [--login [sample]] [--logout] [--as <persona>] [--cookie <name=value>] [--sizes 1440,375] [--schemes light,dark] [--out <folder>] [--format md,json,tasks,html,sarif] [--fail-on any|real|new] [--baseline <results.json>] [--browser <path>] [--json], or izzy audit [<path> ...] --run [--site] [--project <path>], or izzy audit --recheck <finding id> [--run]";
        var run = args.Switch("run");
        // --site with an address, or alone after one (or with --run, for the app's root).
        var site = args.Has("site");
        var siteStart = site ? args.Options.First(o => o.Name == "site").Value : null;
        args.Options.RemoveAll(o => o.Name == "site");
        var listFile = args.Take("urls");
        // --login alone opens a window to log in; --login sample logs in as an izzy kit's sample user; an
        // address after it is the page, as after --site.
        var signIn = args.Has("login");
        var signInWord = signIn ? args.Options.First(o => o.Name == "login").Value : null;
        args.Options.RemoveAll(o => o.Name == "login");
        var sample = string.Equals(signInWord, "sample", StringComparison.OrdinalIgnoreCase);
        var signOut = args.Switch("logout");
        if (signIn && signOut) throw new UsageException("--login and --logout can't go together: --logout deletes the kept login, --login makes a new one in its place.");
        // --as Sales: the page as a persona (izzy preview), by the headers the app's middleware reads.
        var asGiven = args.Take("as");
        if (asGiven is not null && signIn) throw new UsageException("--as audits the page as a persona, and --login logs in: give one of them.");
        var maxPages = args.Take("max-pages") is { } most ? int.TryParse(most, out var limit) && limit >= 1 ? limit : throw new UsageException($"--max-pages takes a number of pages: \"{most}\" isn't one.") : 500;
        var cookies = new List<KeyValuePair<string, string>>();
        while (args.Take("cookie") is { } cookie)
            cookies.Add(cookie.Split('=', 2) is [{ Length: > 0 } name, var value] ? KeyValuePair.Create(name.Trim(), value) : throw new UsageException($"--cookie takes name=value: \"{cookie}\" has no =."));
        var json = args.Switch("json");
        var folder = args.Take("project");
        var given = args.Take("browser");
        var outFolder = args.Take("out");
        var failOn = args.Take("fail-on") ?? "none";
        var baselineFile = args.Take("baseline");
        var recheck = args.Take("recheck");
        var (sizes, colors) = (args.Take("sizes"), args.Take("schemes"));
        var formats = (args.Take("format") ?? "md,json").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var widths = (sizes ?? "1440,375").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => int.TryParse(w, out var width) && width is >= 200 and <= 7680 ? width : throw new UsageException($"--sizes takes widths in pixels, such as 1440,375: \"{w}\" isn't one.")).ToList();
        var schemes = (colors ?? "light,dark").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s is "light" or "dark" ? s : throw new UsageException($"--schemes takes light, dark or both, not \"{s}\".")).ToList();
        NoSettings(args);
        if (failOn is not ("any" or "real" or "new" or "none")) throw new UsageException("--fail-on takes any, real, new or none.");
        if (formats.FirstOrDefault(f => f is not ("md" or "json" or "tasks" or "html" or "sarif")) is { } format) throw new UsageException($"--format takes md, json, tasks, html or sarif, not \"{format}\".");
        if (failOn == "new" && baselineFile is null) throw new UsageException("--fail-on new counts the findings a past run lacks: say which with --baseline <results.json>.");
        JsonObject? baseline = null;
        if (baselineFile is not null)
        {
            var file = Path.GetFullPath(baselineFile, workingDirectory);
            if (!File.Exists(file)) throw new UsageException($"--baseline: there is no {baselineFile}.");
            baseline = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new UsageException($"{baselineFile} isn't a results.json from izzy audit.");
        }
        if (widths.Count == 0 || schemes.Count == 0 || formats.Length == 0) throw new UsageException($"Usage: {usage}");

        // Reports go beside the project when there is one, else here.
        string? csproj = null;
        try { csproj = FindProject(folder); }
        catch (UsageException) when (!run && folder is null) { }
        var home = csproj is null ? workingDirectory : Path.GetDirectoryName(csproj)!;

        var pages = args.Words.Skip(1).ToList();
        if (signInWord is not null && !sample) pages.Insert(0, signInWord);
        // --recheck: the page a past run found the finding on, at that run's widths and schemes.
        JsonObject? past = null;
        if (recheck is not null)
        {
            if (site || listFile is not null || pages.Count > 0) throw new UsageException("--recheck audits the page its finding is on: give the finding's id alone, with --run for this project's app.");
            past = baseline is not null && Audit.Has(baseline, recheck) ? baseline : baseline is null ? Audit.RunWith(Path.Combine(home, ".izzy", "audit"), recheck) : null;
            if (past is null) throw new UsageException(baseline is not null ? $"{baselineFile} has no finding {recheck}." : $"No run in .izzy/audit has a finding {recheck}. Audit the page first, or name a run's results with --baseline <results.json>.");
            var address = (string)Audit.AllFindings(past).First(f => f.Id == recheck).Page["url"]!;
            // A run that started the app (--run) had a port of its own, gone now: this one starts the app again.
            if ((bool?)past["startedApp"] == true && !run)
                throw new UsageException($"Finding {recheck} is from a run that started the app (--run), on a port that's gone now. Recheck it with --run: izzy audit --recheck {recheck} --run");
            // As the run that found it: the same persona, unless this run logs in.
            if (!signIn) asGiven ??= (string?)past["previewAs"];
            // With --run the app has a new port: the page is its path.
            pages.Add(run && Uri.TryCreate(address, UriKind.Absolute, out var before) ? before.PathAndQuery : address);
            try
            {
                if (sizes is null && past["widths"] is JsonArray { Count: > 0 } pastWidths) widths = [.. pastWidths.Select(w => (int)w!)];
                if (colors is null && past["schemes"] is JsonArray { Count: > 0 } pastSchemes) schemes = [.. pastSchemes.Select(c => (string)c!)];
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { throw new UsageException("The earlier run's widths and schemes can't be read: say them with --sizes and --schemes."); }
            if (widths.Any(w => w is < 200 or > 7680) || schemes.Any(c => c is not ("light" or "dark"))) throw new UsageException("The earlier run's widths and schemes can't be read: say them with --sizes and --schemes.");
        }
        // The site's start: the address given with --site, else the first page named (not one of a list's), else the app's root.
        if (site && siteStart is null && pages.Count > 0) (siteStart, pages) = (pages[0], pages[1..]);
        if (listFile is not null)
        {
            var file = Path.GetFullPath(listFile, workingDirectory);
            if (!File.Exists(file)) throw new UsageException($"--urls: there is no {listFile}.");
            pages.AddRange(File.ReadLines(file).Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#'));
            if (pages.Count == 0) throw new UsageException($"{listFile} lists no addresses: one a line.");
        }
        if (site)
        {
            siteStart ??= run ? "/" : throw new UsageException("--site needs the site's address: izzy audit --site https://localhost:5001/, or izzy audit --run --site for this project's app.");
            if (!HasPro)
            {
                error.WriteLine("Auditing a whole site comes with IzzyBlazor Pro. One page is free, and a free account adds verdicts and the other reports: izzy audit <url>. If your account has Pro, run izzy login.");
                return 3;
            }
        }
        // --logout alone deletes the kept login and audits nothing.
        if (signOut && !run && !site && pages.Count == 0)
        {
            output.WriteLine(Audit.SignOut(home) ? "Logged out: the audits' kept login (.izzy/login.json) is deleted." : "No login is kept here for audits.");
            return 0;
        }
        if (sample && csproj is null) throw new UsageException("--login sample reads the sample user from the app's own files: run it in the app's folder, or name the app with --project <path>.");
        // The kit's sample user, read before the app starts: a refusal comes at once. Without --login sample, only
        // whether there is one, for the command a page that needs a login suggests.
        (string Name, string Email, string Password, string SignIn)? SampleUser() => Audit.SampleUser(home, id => Catalog.Items.TryGetValue(id, out var made) ? made.Manifest : null);
        var sampleUser = sample ? SampleUser() ?? throw new UsageException("This app wasn't made from an izzy kit with sample data (its .izzy/items.json names none), so there's no sample user to log in as. Log in yourself with --login.") : default((string Name, string Email, string Password, string SignIn)?);
        if (!run && !site && pages.Count == 0) throw new UsageException($"Say which page: izzy audit https://localhost:5001/, or izzy audit --run to start this project's app. Usage: {usage}");
        if (run && !site && pages.Count == 0) pages.Add("/");
        // Verdicts come from the pack in an account's copy of the catalog and the app's own .izzy/audit.json.
        // Refused before the pages are cut to one, so a refused run doesn't first say what it audits.
        var verdicts = failOn is "real" or "new" || baselineFile is not null || formats.Contains("tasks") || formats.Contains("html") || formats.Contains("sarif");
        if (verdicts && Plan == ItemTier.Free)
        {
            error.WriteLine("A verdict for each finding, tasks.md, report.html, results.sarif, --baseline and --fail-on real or new come with a free IzzyBlazor account. Run izzy login. Without one, --fail-on any fails on any finding.");
            return 4;
        }
        if (pages.Count > 1 && !HasPro)
        {
            error.WriteLine($"Auditing several pages in one run comes with IzzyBlazor Pro: this run audits {pages[0]}.");
            pages.RemoveRange(1, pages.Count - 1);
        }
        var browser = Chromium.Find(given) ?? throw new UsageException("izzy audit needs Chrome, Edge or Chromium, and found none on this machine. Install one, or say where one is with --browser <path>.");

        var pack = (Plan != ItemTier.Free ? proRoot ?? account?.Catalog(error, online: true) : null) is { } catalog && File.Exists(Path.Combine(catalog, ".audit", "pack.json"))
            ? Path.Combine(catalog, ".audit", "pack.json") : null;
        if (verdicts && pack is null) throw new GenerationException("This machine's copy of the catalog has no audit pack, so findings get no verdicts. Run izzy login to download it again.");
        // Several pages are Pro's: said once when Pro is here as a preview.
        if (!json && (site || pages.Count > 1)) PreviewNote();
        var decisions = Path.Combine(home, ".izzy", "audit.json");
        var judge = pack is null ? null : new Audit.Judge(pack, File.Exists(decisions) ? decisions : null);
        // The trace goes into the source of the app that is audited: this project's with --run, or the one --project names.
        var sources = new List<string>();
        if (judge is not null && csproj is not null && (run || folder is not null))
        {
            sources.Add(home);
            try
            {
                var project = ProjectInfo.FromProject(csproj);
                sources.AddRange(((string?[])[project.Host, project.Client]).Where(part => part is not null).Select(part => Path.GetFullPath(Path.Combine(project.Directory!, part!)).TrimEnd(Path.DirectorySeparatorChar)).Where(full => !sources.Contains(full)));
            }
            catch (Exception e) when (e is GenerationException or IOException or System.Xml.XmlException) { }
        }
        if (formats.Contains("sarif") && sources.Count == 0) throw new UsageException("--format sarif puts each finding on its line in the app's source: say where that is with --project <path>, or audit this project's app with --run.");
        _projectFolder = folder;
        var tracer = judge is null ? null : new Audit.Tracer(Library.HasMarks ? Library : Components.Load(Path.Combine(AppContext.BaseDirectory, "components.json")), judge.Fixes, sources);

        var saying = new object();
        void Progress(string line)
        {
            if (json) return;
            lock (saying) error.WriteLine(line);
        }
        // --as: the persona's header value, when the app has Preview as a role; without it, the run is as before.
        string? previewAs = null;
        if (asGiven is not null)
        {
            ProjectInfo? previewProject = null;
            if (csproj is not null)
                try { previewProject = ProjectInfo.FromProject(csproj); }
                catch (Exception e) when (e is GenerationException or IOException or System.Xml.XmlException) { }
            previewAs = PreviewAs(asGiven, previewProject);
            // Me is the browser as it is: nothing to send.
            if (previewAs == "me") previewAs = null;
            if (previewProject is not null && AppPreview.Read(previewProject) is { Installed: false } preview)
            {
                error.WriteLine(preview.Login
                    ? $"warning: --as needs Preview as a role, and {preview.ProgramCs} doesn't have it, so this run audits as before (logged in only with --login or a kept login). izzy preview add sets it up."
                    : $"warning: --as needs Preview as a role, and the app has no login to preview, so this run audits as before.");
                previewAs = null;
            }
        }
        // The run's token: izzy's own IZZY_PREVIEW_TOKEN, given to an app it starts (a new one when it has none), else
        // the one the running app wrote to its obj/izzy/preview-token.
        var previewToken = previewAs is null ? null : Environment.GetEnvironmentVariable(AppPreview.TokenEnvironmentVariable) is { Length: > 0 } fromEnvironment ? fromEnvironment
            : run ? Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_') : null;
        using var app = run ? Audit.App.StartAsync(csproj!, Progress, previewToken).GetAwaiter().GetResult() : null;
        if (previewAs is not null && previewToken is null)
        {
            var tokenFile = csproj is null ? null : Path.Combine(Path.GetDirectoryName(csproj)!, AppPreview.TokenFile);
            if (tokenFile is null)
                throw new UsageException($"--as needs the running app's preview token: run izzy in the app's folder (or name it with --project), where izzy reads {AppPreview.TokenFile}, or set {AppPreview.TokenEnvironmentVariable} to the token the app was started with.");
            if (!File.Exists(tokenFile))
                throw new UsageException($"--as needs the running app's preview token, and {Path.GetRelativePath(workingDirectory, tokenFile).Replace('\\', '/')} isn't there: the app writes it when it starts in Development. Start the app (dotnet run, or F5) and audit again, or let izzy start it: izzy audit <path> --run --as {asGiven}.");
            previewToken = File.ReadAllText(tokenFile).Trim();
        }
        var previewHeaders = previewAs is null ? null : new Dictionary<string, string> { [AppPreview.AsHeader] = previewAs, [AppPreview.TokenHeader] = previewToken! };
        string Resolve(string page)
        {
            if (app is not null && page.StartsWith('/')) return app.Url + page;
            var address = page.Contains("://", StringComparison.Ordinal) ? page : "http://" + page;
            return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.ToString()
                : throw new UsageException(run ? $"\"{page}\" isn't a path in the app (/orders) or an address." : $"\"{page}\" isn't an address: izzy audit https://localhost:5001/orders.");
        }
        var urls = pages.Select(Resolve).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // A login made now, or the one kept for this site's host: its cookies go with every request to that host.
        var first = new Uri(site ? Resolve(siteStart!) : urls[0]);
        // The app refuses a preview it can't make (a stale token, an unknown persona) with a 400 and its reason: said before any page loads.
        // An answer without X-Izzy-Preview wasn't made as the persona: auditing it would audit the real user.
        if (previewHeaders is not null)
        {
            var (answered, refused, confirmed) = Audit.PreviewAnswer(first, previewHeaders).GetAwaiter().GetResult();
            if (refused is not null)
                throw new UsageException($"The app refused --as {asGiven} ({previewAs}): {refused} "
                    + (refused.Contains("token", StringComparison.OrdinalIgnoreCase)
                        ? $"The token izzy read isn't the running app's: restart the app so it writes a new {AppPreview.TokenFile}, or let izzy start it with --run."
                        : "izzy preview lists the personas the app knows."));
            if (answered && !confirmed)
                throw new UsageException($"{first} didn't answer as {previewAs}: its response has no {AppPreview.ConfirmHeader} header, so the audit would see the real user. "
                    + "The app isn't running in Development, its Program.cs has no app.UseIzzyPreview() (izzy preview add), its IzzyBlazor is older than Preview as a role (izzy upgrade), or the address is another app's.");
        }
        if (previewAs is not null) Progress($"Auditing as {previewAs}");
        bool HasSample()
        {
            if (sampleUser is not null) return true;
            if (csproj is null) return false;
            try { return SampleUser() is not null; }
            catch (UsageException) { return false; }
        }
        // What logs in for this run, for a page that asks: its own page and --run, with sample when the app has one.
        var signInAgain = $"izzy audit {(run ? first.PathAndQuery : first.ToString())}{(run ? " --run" : "")}{(site ? " --site" : "")} --login{(HasSample() ? " sample" : "")}";
        if (signOut && Audit.SignOut(home)) Progress("Logged out: the kept login is deleted, so this run is logged out.");
        Audit.SignedIn? session = null;
        var tried = false;
        if (signIn)
        {
            string? who = null;
            List<JsonObject> jar;
            if (sampleUser is { } user)
            {
                Progress($"Logging in as {user.Name} ({user.Email})");
                jar = Audit.SignInAs(browser, first, new Uri(first, user.SignIn), user.Email, user.Password).GetAwaiter().GetResult();
                who = user.Email;
            }
            // The window's words are for the person at it: said even with --json, on stderr.
            else jar = Audit.SignInByHand(browser, first, line => { lock (saying) error.WriteLine(line); }).GetAwaiter().GetResult();
            session = new Audit.SignedIn(first.Host, DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture), who, jar);
            Audit.SaveSignIn(home, session);
            tried = true;
            Progress("Logged in. The audits after this one use the same login (kept in .izzy/login.json) until the app stops taking it; --logout deletes it.");
        }
        // A persona other than me is the user: the kept login isn't needed.
        else if (!signOut && previewAs is null or "me" && Audit.SavedSignIn(home, first) is { } kept)
        {
            tried = true;
            var day = kept.At.Length >= 10 ? kept.At[..10] : "an earlier run";
            // Asked first: a login the app no longer takes isn't announced as one.
            if (Audit.Admitted(first, kept.Cookies).GetAwaiter().GetResult() == Audit.Out)
                Progress($"The login kept on {day} no longer lets {first.PathAndQuery} in, so this run is logged out. Log in again: {signInAgain}");
            else
            {
                session = kept;
                Progress($"Logged in{(kept.As is { } who ? $" as {who}" : "")} with the login kept on {day}.");
            }
        }
        var signInUse = new Audit.SignInUse(first.Host, session?.Pairs.Where(p => !cookies.Any(c => c.Key == p.Key)).ToList() ?? [], tried, signInAgain);
        if (site)
        {
            var start = Resolve(siteStart!);
            Progress($"Looking for the pages of {start}");
            var found = Audit.Discover(new Uri(start), maxPages, [.. cookies, .. signInUse.Cookies], previewHeaders).GetAwaiter().GetResult();
            Progress(found.FromSitemap ? $"sitemap.xml lists {found.Found} page{(found.Found == 1 ? "" : "s")}." : $"No sitemap.xml: {found.Pages.Count} page{(found.Pages.Count == 1 ? "" : "s")} found by following links.");
            if (found.Found > found.Pages.Count)
                error.WriteLine(found.FromSitemap ? $"This run audits the first {found.Pages.Count} of them. For more, raise --max-pages." : $"The search stopped at {found.Pages.Count} pages, and the site has more. For more, raise --max-pages.");
            urls = [.. urls.Concat(found.Pages).Distinct(StringComparer.OrdinalIgnoreCase)];
        }

        // A long run is shared between up to three browsers.
        var loads = urls.Count * (widths.Count * schemes.Count + 1);
        var browsers = loads >= 24 ? Math.Clamp(Environment.ProcessorCount / 2, 1, 3) : 1;
        // report.html has a picture of each element it shows: taken now, while its page is open.
        // --json alone writes no files, so it takes none; with --out it writes report.html, pictures and all.
        var pictures = formats.Contains("html") && (!json || outFolder is not null) ? new Audit.Pictures() : null;
        var results = Audit.Run(browser, urls, widths, schemes, Generator.IzzyBlazorVersion, Progress, judge, cookies, browsers, tracer, pictures, sweeps: true,
            // One page names the elements axe couldn't decide, up to 20 of a rule; a site's run would carry tens of thousands.
            undecided: urls.Count == 1 ? 20 : 0, signIn: signInUse, headers: previewHeaders).GetAwaiter().GetResult();
        if (previewAs is not null) results["previewAs"] = previewAs;
        if (run) results["startedApp"] = true;
        if (session is not null) results["signIn"] = new JsonObject { ["as"] = session.As, ["at"] = session.At, ["kept"] = ".izzy/login.json" };
        if (baseline is not null) Audit.Compare(results, baseline, baselineFile!.Replace('\\', '/'));
        if (past is not null) results["recheck"] = Audit.Recheck(results, past, recheck!);
        var failing = failOn switch
        {
            "any" => Audit.Findings(results),
            "real" => Audit.Count(results, Audit.Real),
            "new" => Audit.Count(results, Audit.Real, newOnly: true),
            _ => 0,
        };
        var exit = failing > 0 ? 5 : 0;
        // A page behind a login, or one the account may not open, loaded, and its reports say so: that isn't a page that couldn't be opened.
        if (results["pages"]!.AsArray().All(p => p!["error"] is not null && p["signInRequired"] is null && p["accessDenied"] is null))
        {
            error.WriteLine($"izzy couldn't open {urls[0]}: {(string)results["pages"]![0]!["error"]!}");
            return 1;
        }
        // A build that fails on findings can't pass on a page that wasn't checked: the report is still written.
        if (failOn != "none" && exit == 0 && Audit.Unchecked(results) is { Count: > 0 } missed)
        {
            error.WriteLine($"{missed.Count} of {results["pages"]!.AsArray().Count} page loads weren't checked (they didn't open, needed a login or answered with an error), so this run can't pass --fail-on {failOn}.");
            exit = 1;
        }
        // A finding looked for again: still there is 5, as a finding under --fail-on; not looked at is an error.
        if (results["recheck"] is { } again) exit = (string)again["state"]! switch { Audit.StillThere => 5, Audit.Fixed or Audit.Closed => exit, _ => exit == 0 ? 1 : exit };
        // --json prints the results and writes no files, unless --out says where: an editor reads the answer and
        // keeps the reports. The printed results then name the folder and its files.
        if (json && outFolder is null)
        {
            Print(results);
            return exit;
        }
        var target = outFolder is not null ? Path.GetFullPath(outFolder, workingDirectory) : Path.Combine(home, ".izzy", "audit", DateTime.Now.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(target);
        // The pictures as files too, named in the data: report.html holds its own copies, so it stays one file.
        pictures?.Save(target, results);
        if (formats.Contains("json")) File.WriteAllText(Path.Combine(target, "results.json"), results.ToJsonString(Json).ReplaceLineEndings("\n") + "\n");
        if (formats.Contains("md")) File.WriteAllText(Path.Combine(target, "report.md"), Audit.Markdown(results));
        if (formats.Contains("tasks")) File.WriteAllText(Path.Combine(target, "tasks.md"), Audit.Tasks(results));
        if (formats.Contains("html")) File.WriteAllText(Path.Combine(target, "report.html"), Audit.Html(results, pictures));
        if (formats.Contains("sarif"))
        {
            // Code scanning reads paths from the repository's root.
            var repository = home;
            for (var dir = new DirectoryInfo(home); dir is not null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git"))) { repository = dir.FullName; break; }
            var prefix = Path.GetRelativePath(repository, home).Replace('\\', '/') is var from && from != "." ? from + "/" : "";
            File.WriteAllText(Path.Combine(target, "results.sarif"), Audit.Sarif(results, prefix).ToJsonString(Json).ReplaceLineEndings("\n") + "\n");
        }
        if (json)
        {
            var printed = results.DeepClone().AsObject();
            printed["written"] = new JsonObject
            {
                ["folder"] = target.Replace('\\', '/'),
                ["files"] = new JsonArray([.. new[] { ("md", "report.md"), ("json", "results.json"), ("tasks", "tasks.md"), ("html", "report.html"), ("sarif", "results.sarif") }.Where(f => formats.Contains(f.Item1)).Select(f => (JsonNode)f.Item2)]),
            };
            Print(printed);
            return exit;
        }
        if (results["recheck"] is JsonObject looked) output.Write(Audit.Rechecked(looked));
        output.Write(Audit.Summary(results));
        // Beside the project it is a short path from here; somewhere else it is the whole path.
        var shown = (Path.GetRelativePath(workingDirectory, target) is var near && !near.StartsWith("..", StringComparison.Ordinal) ? near : target).Replace('\\', '/');
        output.WriteLine(formats.Contains("md") ? $"Report: {shown}/report.md" : formats.Contains("html") ? $"Report: {shown}/report.html" : formats.Contains("tasks") ? $"Tasks: {shown}/tasks.md" : formats.Contains("sarif") ? $"Results: {shown}/results.sarif" : $"Results: {shown}/results.json");
        if (formats.Contains("md") && formats.Contains("html")) output.WriteLine($"For a client: {shown}/report.html");
        return exit;
    }

    int Login(Args args)
    {
        var session = Account(args, "izzy login [--no-browser]", "no-browser");
        return session.Login(output, error, browser: !args.Switch("no-browser"));
    }

    // izzy feedback "The task list repeats a finding" --about "izzy audit --format tasks": a post in the
    // Pro preview feedback discussions. Without the words it asks for them; either way it shows the post
    // and sends it on a yes. An editor gives the words, its own name and --yes, having asked itself.
    int Feedback(Args args)
    {
        const string usage = "izzy feedback [\"<what happened>\"] [--about \"<command>\"] [--yes] [--json]";
        if (args.Words.Count > 2) throw new UsageException($"Put what happened in quotes. Usage: {usage}");
        var (about, from, yes, json) = (args.Take("about"), args.Take("from"), args.Switch("yes"), args.Switch("json"));
        if (args.Options.FirstOrDefault() is { Name: { } unknown }) throw new UsageException($"Unknown option --{unknown}. Usage: {usage}");
        var text = args.Words.Count == 2 ? args.Words[1] : null;
        if (json && (text is null || !yes)) throw new UsageException("--json takes what happened as a word and --yes: izzy feedback \"<what happened>\" --yes --json.");
        var session = account ?? throw new UsageException("This izzy has no account service.");
        if (session.NoFeedback() is var (refused, why))
        {
            error.WriteLine(why);
            return refused;
        }

        var reader = input ?? Console.In;
        if (text is null)
        {
            output.WriteLine("What happened? Write as much as you need, then end with an empty line.");
            var lines = new List<string>();
            while (reader.ReadLine() is { } line && (line.Trim().Length > 0 || lines.Count == 0)) lines.Add(line);
            text = string.Join('\n', lines);
            if (about is null)
            {
                output.WriteLine("Which izzy command was it about? Press Enter to skip.");
                about = reader.ReadLine();
            }
        }
        text = text.Trim();
        about = string.IsNullOrWhiteSpace(about) ? null : about.Trim();
        if (FeedbackText.Problem(text, about) is { } problem)
        {
            error.WriteLine(problem);
            return 1;
        }

        if (!yes)
        {
            output.WriteLine("This goes to IzzyBlazor's public discussions on GitHub, with your plan and without your name, email or account:");
            // As written: the words are the person's, not a command of izzy's to show as this app runs it.
            _data.Write($"\n{string.Join('\n', text.Split('\n').Select(line => "  " + line.TrimEnd()))}\n\n{(about is null ? "" : $"  Command: {about}\n")}  izzy {session.Where}\n  Plan: {(session.Preview ? "Pro preview" : "Pro")}\n{(from is null ? "" : $"  Sent from {from}\n")}\n");
            output.WriteLine("For anything private, write to support@izzyblazor.com instead.");
            output.Write("Post it? [y/N] ");
            var answer = reader.ReadLine();
            if (answer?.Trim().ToLowerInvariant() is not ("y" or "yes"))
            {
                // Nobody there to ask (a script, an agent): it says how to post without the question.
                output.WriteLine(answer is null ? "\nNot posted. To post without being asked, add --yes." : "Not posted.");
                return answer is null ? 1 : 0;
            }
        }

        var (exit, message) = session.SendFeedback(text, about, from);
        if (exit != 0)
        {
            error.WriteLine(message);
            return exit;
        }
        if (json) Print(new JsonObject { ["url"] = message });
        else output.WriteLine($"Posted: {message}");
        return 0;
    }

    AccountSession Account(Args args, string usage, string? allowed = null)
    {
        Words(args, 1, usage);
        if (args.Options.FirstOrDefault(o => o.Name != allowed) is { Name: { } unknown }) throw new UsageException($"Unknown option --{unknown}. Usage: {usage}");
        return account ?? throw new UsageException("This izzy has no account service.");
    }

    int List(Args args)
    {
        // izzy list tokens: the library's CSS variables; izzy list icons [<word>]: its icons.
        if (args.Words.Count == 2 && args.Words[1].Equals("tokens", StringComparison.OrdinalIgnoreCase)) return DescribeTokens(args);
        if (args.Words.Count >= 2 && args.Words[1].Equals("icons", StringComparison.OrdinalIgnoreCase)) return DescribeIcons(args);
        // izzy list block: the kind is a word, as it is in izzy add block hero.
        const string usage = "izzy list [starter|kit|page|layout|block|component|tokens|icons] [--tag <tag>] [--json]";
        if (args.Words.Count > 2) throw new UsageException($"Usage: {usage}");
        if (args.Take("kind") is { } option) throw new UsageException($"The kind is a word: izzy list {option.ToLowerInvariant()}.");
        var kind = args.Words.Count == 2 ? args.Words[1] : null;
        // --tag Marketing: the items with that tag (what they're for); components have none.
        var tag = args.Take("tag");
        var components = tag is null && (kind is null || kind.Equals("component", StringComparison.OrdinalIgnoreCase));
        if (kind is not null && !components && !Enum.GetValues<ItemKind>().Any(k => k is not (ItemKind.Setup or ItemKind.Service) && k.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase)))
            throw new UsageException($"\"{kind}\" isn't a kind of item. Usage: {usage}");
        var json = args.Switch("json");
        NoSettings(args);
        // A tool with no component data still lists the catalog.
        if (kind is null && !File.Exists(Path.Combine(AppContext.BaseDirectory, "components.json")))
        {
            components = false;
            error.WriteLine("This izzy has no component data (components.json is missing beside it), so the components aren't listed. Reinstall the tool.");
        }
        var items = Catalog.Items.Values.Select(i => i.Manifest)
            .Where(m => m.Kind is not (ItemKind.Setup or ItemKind.Service))
            .Where(m => kind is null || m.Kind.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase))
            .Where(m => tag is null || m.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToList();
        if (tag is not null && items.Count == 0)
            throw new UsageException($"No item has the tag \"{tag}\". The tags: {string.Join(", ", Catalog.Items.Values.SelectMany(i => i.Manifest.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))}.");
        if (json)
        {
            Print(new JsonArray(items.Select(m => (JsonNode)new JsonObject
            {
                ["id"] = m.Id, ["name"] = m.Name, ["kind"] = Lower(m.Kind), ["tags"] = new JsonArray([.. m.Tags.Select(t => (JsonNode)t)]),
                ["tier"] = Lower(m.Tier), ["summary"] = m.Summary,
                ["keywords"] = new JsonArray(m.Keywords.Select(k => (JsonNode)k).ToArray()),
                ["docs"] = Pictures.Docs(m), ["picture"] = Pictures.Card(m),
                ["proChoices"] = ProChoices(m),
            }).Concat(components ? Library.Documented.Select(c => (JsonNode)Components.ListEntry(c)) : []).ToArray()));
            return 0;
        }
        if (kind is not null && components)
        {
            // izzy list component: a row each, in the docs' groups.
            var named = Library.Documented.ToList();
            var wide = named.Max(c => ((string)c["name"]!).Length);
            foreach (var c in named) output.WriteLine($"{((string)c["name"]!).PadRight(wide)}  {(string?)c["category"],-17}  {(string?)c["summary"]}");
            return 0;
        }
        // A heading a kind when everything is listed (starters, kits, blocks, then the components); one kind is its rows alone.
        var width = items.Count == 0 ? 0 : items.Max(m => m.Id.Length);
        foreach (var group in items.GroupBy(m => m.Kind).OrderBy(g => g.Key switch { ItemKind.Starter => 0, ItemKind.Kit => 1, ItemKind.Page => 2, ItemKind.Layout => 3, ItemKind.Block => 4, _ => 5 }))
        {
            if (kind is null)
            {
                // A page template is described as a block is; crud, page and razor by their own command's --help --json.
                var alone = group.Where(m => m.NamedAlone()).Select(m => m.Id).ToList();
                var describe = group.Key is ItemKind.Starter or ItemKind.Kit or ItemKind.Block or ItemKind.Page or ItemKind.Layout ? $"each described by izzy show {Lower(group.Key)} <id>" : $"each with its settings from izzy add {string.Join("|", group.Select(m => m.Id))} --help --json";
                if (group.Key == ItemKind.Page && alone.Count > 0) describe += $" ({string.Join(", ", alone)}: izzy add <command> --help --json)";
                output.WriteLine($"{group.Key}s ({group.Count()}), {describe}:");
            }
            foreach (var m in group)
            {
                var pro = m.Parameters.Where(p => p.ProChoices.Count > 0).Select(p => $"{p.Name} {string.Join(", ", p.ProChoices)}").ToList();
                // An item that's free without an account says so where it has Pro choices too: crud's grid is free.
                var tier = m.Tier switch { ItemTier.Pro => " (Pro)", ItemTier.Account => " (free account)", _ => pro.Count > 0 ? " (free)" : "" };
                output.WriteLine($"{(kind is null ? "  " : "")}{m.Id.PadRight(width)}  {m.Summary}{tier}{(pro.Count > 0 ? $" (Pro: {string.Join("; ", pro)})" : "")}");
            }
            if (kind is null)
            {
                output.WriteLine();
            }
        }
        if (components)
        {
            // With everything else, the components are names only, a line a group: izzy list component has their rows.
            var groups = Library.Documented.GroupBy(c => (string)c["category"]!).ToList();
            output.WriteLine($"Components ({groups.Sum(g => g.Count())}), each described by izzy show component <Name>:");
            foreach (var g in groups) output.WriteLine($"  {g.Key}: {string.Join(", ", g.Select(c => (string)c["name"]!))}");
        }
        return 0;
    }

    // izzy color: the app's own colors (izzy color add), with their values and where they're used.
    int ListTokens(Args args)
    {
        Words(args, 2, "izzy color [list] [--project <path>] [--json]");
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        LibraryTheme? theme = null;
        if (json)
        {
            try { theme = LoadTheme(quiet: true); }
            catch (UsageException) { }
        }
        var (tokens, warnings) = AppTokens.List(project, theme is null ? null : theme.Palette);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Library.Version,
                ["tokens"] = new JsonArray(tokens.Select(t => (JsonNode)t).ToArray()),
                ["warnings"] = new JsonArray(warnings.Select(w => (JsonNode)w).ToArray()),
                ["warningsDetail"] = WarningDetails.Of(warnings),
            });
            return 0;
        }
        if (tokens.Count == 0) output.WriteLine($"The app has no colors of its own yet ({AppTokens.Stylesheet(project)}). izzy color add <name> --light <color> adds one.");
        else
        {
            var rows = tokens.Select(t => ((string)t["name"]!, (string?)t["light"] ?? "", (string?)t["dark"] ?? "",
                t["on"] is { } on ? (string?)on["light"] == (string?)on["dark"] ? (string?)on["light"] ?? "" : $"{(string?)on["light"]} | {(string?)on["dark"]}" : "",
                string.Join(", ", t["members"]!.AsArray().Select(m => (string)m!["write"]!)), (int)t["uses"]!)).ToList();
            var w = new[] { "Name".Length, "Light".Length, "Dark".Length, "Text on it".Length };
            foreach (var r in rows) { w[0] = Math.Max(w[0], r.Item1.Length); w[1] = Math.Max(w[1], r.Item2.Length); w[2] = Math.Max(w[2], r.Item3.Length); w[3] = Math.Max(w[3], r.Item4.Length); }
            output.WriteLine($"{"Name".PadRight(w[0])}  {"Light".PadRight(w[1])}  {"Dark".PadRight(w[2])}  {"Text on it".PadRight(w[3])}  Members, uses");
            foreach (var r in rows)
                output.WriteLine($"{r.Item1.PadRight(w[0])}  {r.Item2.PadRight(w[1])}  {r.Item3.PadRight(w[2])}  {r.Item4.PadRight(w[3])}  {(r.Item5.Length > 0 ? r.Item5 : "none")}, {(r.Item6 == 1 ? "1 use" : $"{r.Item6} uses")}");
        }
        foreach (var warning in warnings) error.WriteLine($"warning: {warning}");
        return 0;
    }

    int Describe(Args args)
    {
        if (args.Words.Count > 1 && args.Words[1].Equals("component", StringComparison.OrdinalIgnoreCase)) return DescribeComponent(args);
        // show page <id> is a page template (legal, audit-log); show page alone is the page generator, whose settings are add page's.
        if (args.Words[0] == "show" && args.Words.Count > 1 && args.Words[1].ToLowerInvariant() is "app" or "database" or "auth" or "email" or "token" or "tokens" or "icons" or "page" or "razor" or "crud" or "init"
            && !(args.Words.Count > 2 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase)))
            throw args.Words[1].ToLowerInvariant() switch
            {
                "tokens" => new UsageException("izzy list tokens lists the library's CSS variables."),
                "icons" => new UsageException("izzy list icons [<word>] finds the library's icons."),
                "token" => new UsageException("izzy color add --help --json gives a color's settings."),
                "page" or "razor" or "crud" => new UsageException($"izzy add {args.Words[1].ToLowerInvariant()} --help --json gives its settings."),
                "init" => new UsageException("izzy init --help --json gives its settings."),
                var service => MovedToGroup("describe", service),
            };
        var item = Item(args, "izzy show", "izzy show starter|kit|page|layout|block <id> [--json]; izzy add crud|page|razor --help --json and izzy init --help --json give those commands' settings");
        var json = args.Switch("json");
        var m = item.Manifest;
        // izzy add crud Activity: --help --json the settings' defaults for that model in this app, as add crud works them out.
        var model = m.Id == "crud" ? args.Take("model") : null;
        // add crud --help --json --project: the models; add page --help --json --project: Nav's default is whether the app has a menu for the link to go in.
        var projectPath = model is not null || m.Id is "crud" or "page" or "razor" or "init" || m.Kind is ItemKind.Page or ItemKind.Layout ? args.Take("project") : null;
        NoSettings(args);
        // A page template, in an app (--project, else the one izzy is run in): whether it fits and whether the app has it.
        ProjectInfo? templateProject = null;
        if (m.Kind == ItemKind.Page && m.Id is not ("page" or "razor" or "crud") && json)
        {
            try { templateProject = ProjectInfo.FromProject(FindProject(projectPath)); }
            catch (UsageException) when (projectPath is null) { }
        }
        var crudProject = m.Id == "crud" && (model is not null || projectPath is not null) ? ProjectInfo.FromProject(FindProject(projectPath)) : null;
        var defaults = model is not null ? Crud.Defaults(crudProject!, model) : null;
        string? navNote = null;
        List<string>? access = null;
        if ((m.Id == "page" || m.Kind == ItemKind.Layout) && projectPath is not null)
        {
            var pageProject = ProjectInfo.FromProject(FindProject(projectPath));
            var (navFile, nav) = Pages.Nav(pageProject);
            // Everyone, and with login Authenticated and the app's policies.
            access = ["Everyone"];
            if (Crud.SignsIn(pageProject.ReadFile(pageProject.Host + "Program.cs") ?? "")) access.AddRange(["Authenticated", .. AppPolicies.Read(pageProject).Policies.Select(p => p.Name)]);
            defaults = new Dictionary<string, object> { ["Nav"] = nav is not null };
            navNote = nav is not null
                ? $"Adds a link to the page in {navFile}."
                : "This app has no menu izzy adds links to (a menu of NavItem tags in a layout), so with Nav nothing is added and a note says where to add the link.";
        }
        if (json)
        {
            // The schema as written, with each setting's option and a title, for forms and MCP tool inputs.
            var schema = m.Schema.DeepClone().AsObject();
            foreach (var p in m.Parameters)
            {
                var property = schema["properties"]![p.Name]!.AsObject();
                property["x-option"] = p.Option;
                if (Pictures.Choices(m, p) is { } pictures) property["x-pictures"] = pictures;
                // A label for a form: the manifest's own, else the name in words.
                if (property["title"] is null) property["title"] = Titles.For(p.Name);
                if (defaults?.GetValueOrDefault(p.Name) is { } value) property["default"] = value is bool b ? JsonValue.Create(b) : JsonValue.Create((string)value);
                if (p.Name == "Nav" && navNote is not null) property["description"] = navNote;
                if (p.Name == "Access" && access is not null) property["x-suggestions"] = new JsonArray([.. access.Select(a => (JsonNode)a)]);
            }
            // A new app's name (-n) and folder (-o) come first, so a form builds itself from these as from the rest.
            if (m.Kind.MakesProject())
            {
                var own = schema["properties"]!.AsObject();
                var all = new JsonObject
                {
                    ["Name"] = new JsonObject
                    {
                        ["type"] = "string", ["default"] = "", ["x-option"] = "name", ["title"] = "Name", ["x-priority"] = "important",
                        ["description"] = "The app's name, for its project and namespace: the folder's name by default.",
                    },
                    ["Output"] = new JsonObject
                    {
                        ["type"] = "string", ["default"] = "", ["x-option"] = "output", ["title"] = "Location", ["x-format"] = "folder", ["x-relative"] = false,
                        ["description"] = "The folder the app goes in: a new folder named for the app, in the current folder, by default.",
                    },
                };
                foreach (var (key, node) in own.ToList())
                {
                    own.Remove(key);
                    all[key] = node;
                }
                schema["properties"] = all;
            }
            // izzy add page list|details|form: crud's settings but Mode, which the command fixes, and the part's own actions.
            if (_describedPart is { } describedPart && m.Id == "crud")
            {
                schema["properties"]!.AsObject().Remove("Mode");
                // A part is for a model the app has: --sample makes one with all its pages.
                schema.Remove("x-one-of");
                schema["required"] = new JsonArray("Model");
                schema["properties"]!["Actions"]!["default"] = describedPart switch { "Details" => "View", "Form" => "Add,Edit", _ => "" };
            }
            var described = new JsonObject
            {
                ["id"] = m.Id, ["name"] = m.Name, ["kind"] = Lower(m.Kind), ["tags"] = new JsonArray([.. m.Tags.Select(t => (JsonNode)t)]), ["tier"] = Lower(m.Tier),
                ["summary"] = m.Summary,
                ["keywords"] = new JsonArray(m.Keywords.Select(k => (JsonNode)k).ToArray()),
                ["docs"] = Pictures.Docs(m), ["picture"] = Pictures.Card(m), ["screens"] = Pictures.Screens(m),
                ["components"] = new JsonArray(m.Components.Select(c => (JsonNode)c).ToArray()),
                ["modes"] = new JsonObject(m.Modes.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
                ["modesNote"] = m.ModesNote,
                ["accessibility"] = new JsonArray(m.Accessibility.Select(a => (JsonNode)a).ToArray()),
                ["requires"] = new JsonArray(m.Requires.Select(a => (JsonNode)a).ToArray()),
                ["considerations"] = new JsonArray(m.Considerations.Select(a => (JsonNode)a).ToArray()),
                ["parameters"] = schema,
            };
            // With a project: the models in it crud would take, each with the modes it can have and why not the other.
            if (crudProject is not null) described["models"] = Crud.Models(crudProject, Plan == ItemTier.Pro, _describedPart);
            // izzy init --help --json in an app (or with --project): what init would find there, as its preview says.
            if (m.Id == "init")
            {
                ProjectInfo? initProject = null;
                try { initProject = ProjectInfo.FromProject(FindProject(projectPath)); }
                catch (UsageException) when (projectPath is null) { }
                if (initProject is not null) described["app"] = AppFoundJson(initProject);
            }
            if (m.Kind == ItemKind.Page)
            {
                described["route"] = TemplateRoute(m);
                described["migration"] = TemplateMigrations.GetValueOrDefault(m.Id);
            }
            // The admin pages: the policy each asks for and who has it.
            if (AdminAccess(m.Id, templateProject) is { } adminAccess) described["access"] = adminAccess;
            if (templateProject is not null)
                foreach (var (key, value) in TemplateInApp(item, templateProject)) described[key] = value?.DeepClone();
            Print(described);
            return 0;
        }
        output.WriteLine($"{m.Name} ({m.Id}), {Lower(m.Kind)}{m.Tier switch { ItemTier.Pro => ", Pro", ItemTier.Account => ", free account", _ => "" }}");
        if (m.Summary is not null) output.WriteLine(m.Summary);
        output.WriteLine();
        if (m.Requires.Count > 0)
        {
            output.WriteLine("It needs:");
            foreach (var need in m.Requires) output.WriteLine($"  - {need}");
            output.WriteLine();
        }
        if (m.Considerations.Count > 0)
        {
            output.WriteLine("Good to know:");
            foreach (var point in m.Considerations) output.WriteLine($"  - {point}");
            output.WriteLine();
        }
        output.WriteLine(m.Kind.MakesProject() ? $"{m.NewCommand()} -n <name> [settings]" : m.Kind == ItemKind.Setup ? "izzy init [settings]" : $"{m.AddCommand()} [settings]");
        output.WriteLine();
        output.WriteLine("Settings:");
        foreach (var p in m.Parameters.Where(p => !p.Hidden))
        {
            var values = p.Type switch
            {
                ParameterType.Choice => string.Join(" | ", p.Choices.Select(c => p.ProChoices.Contains(c) ? $"{c} (Pro)" : c)),
                ParameterType.Bool => "true | false",
                ParameterType.Int => "<number>",
                ParameterType.List => "<text>, once per value",
                _ => "<text>",
            };
            output.WriteLine($"  --{p.Option} {values}{(p.Default.Length > 0 ? $"  (default {p.Default})" : "")}");
            if (p.Description is not null) output.WriteLine($"      {p.Description}");
        }
        return 0;
    }

    int Add(Args args)
    {
        if (args.Words.Count > 1 && args.Words[1].Equals("component", StringComparison.OrdinalIgnoreCase)) return AddComponent(args);
        if (args.Words.Count > 1 && args.Words[1].Equals("users-page", StringComparison.OrdinalIgnoreCase))
            throw new UsageException("izzy add users-page is izzy add page users now.");
        // izzy add page users: the Users page, which writes the app's roles and policy as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("users", StringComparison.OrdinalIgnoreCase))
            return AddUsers(args);
        // izzy add page roles (Pro): roles and their permissions, which writes the app's policies as permissions as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("roles", StringComparison.OrdinalIgnoreCase))
            return AddRoles(args);
        // izzy add page audit-log (Pro): the audit log, which writes the app's policy, context and models as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("audit-log", StringComparison.OrdinalIgnoreCase))
            return AddAuditLog(args);
        // izzy add page notes (Pro): notes on a record, which writes the app's context, Program.cs and policy as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("notes", StringComparison.OrdinalIgnoreCase))
            return AddNotes(args);
        // izzy add page help-center (Pro): a help center and its editor, which writes the app's context, Program.cs, policy and menu as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("help-center", StringComparison.OrdinalIgnoreCase))
            return AddHelpCenter(args);
        // izzy add page contact-form (Pro): a contact form that emails a link to confirm, which writes the app's context, Program.cs, settings and menu as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("contact-form", StringComparison.OrdinalIgnoreCase))
            return AddContactForm(args);
        // izzy add page notifications (Pro): notifications, which writes the app's context, Program.cs and header as well as its files.
        if (args.Words.Count == 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("notifications", StringComparison.OrdinalIgnoreCase))
            return AddNotifications(args);
        // izzy add page reports <Model> (Pro): a page that sums up a model's records by month, quarter or year.
        if (args.Words.Count >= 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].Equals("reports", StringComparison.OrdinalIgnoreCase))
            return AddReports(args);
        // izzy add page list|details|form <Model> (Pro): one of crud's Pages-mode pages alone, on crud's engine and options.
        string? part = null;
        if (args.Words.Count >= 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase) && args.Words[2].ToLowerInvariant() is "list" or "details" or "form")
        {
            var which = args.Words[2].ToLowerInvariant();
            if (args.Has("sample")) throw new UsageException($"--sample makes a sample model with its pages: izzy add crud --sample. After it, izzy add page {which} {CrudSample.Model} makes this page for it.");
            if (args.Words.Count != 4) throw new UsageException($"Usage: izzy add page {which} <Model>, such as izzy add page {which} Customer.");
            if (args.Has("mode")) throw new UsageException($"izzy add page {which} makes one page of Pages mode: --mode goes with izzy add crud.");
            if (args.Has("part")) throw new UsageException($"izzy add page {which} has no setting --part.");
            if (!HasPro)
            {
                error.WriteLine($"A model's {which} page alone (izzy add page {which}) comes with IzzyBlazor Pro, as crud's Pages mode does. izzy add crud {args.Words[3]} makes the grid page with a free account. If your account has Pro, run izzy login.");
                return 3;
            }
            part = char.ToUpperInvariant(which[0]) + which[1..];
            args.Words.RemoveAt(2);
            args.Words[1] = "crud";
        }
        if (args.Words.Count > 1 && args.Words[1].ToLowerInvariant() is "token" or "database" or "auth" or "email" or "policy" or "users")
            throw MovedToGroup("add", args.Words[1]);
        // izzy add block hero: the kind, then the id. izzy add crud <Model>: the model after it.
        // izzy add page --name Orders, izzy add razor --name OrderSummary: a new page, or a component with no route.
        if (args.Words.Count == 2 && args.Words[1].Equals("layout", StringComparison.OrdinalIgnoreCase))
            throw new UsageException("Usage: izzy add layout <id> --name <Name>, such as izzy add layout dashboard-focus --name Sales. izzy list layout lists them.");
        var made = args.Words.Count == 2 && args.Words[1].ToLowerInvariant() is "page" or "razor" ? args.Words[1].ToLowerInvariant() : null;
        var isCrud = args.Words.Count > 1 && args.Words[1].Equals("crud", StringComparison.OrdinalIgnoreCase);
        // izzy add crud --sample: a model of its own, with records, and no database.
        var sample = isCrud && CrudSample.Asked(args);
        // izzy add crud Customer Order: pages for each model, in one run (Pro).
        var crud = args.Words.Count >= 3 && isCrud;
        if (args.Words.Count == 2 && isCrud) throw new UsageException("Usage: izzy add crud <Model> [<Model> ...], such as izzy add crud Customer. With no model yet, izzy add crud --sample makes one with sample records.");
        var item = crud ? Catalog["crud"] : made is not null ? Catalog[made] : Item(args, "izzy add", "izzy add block <id>");
        if (item.Manifest.Kind == ItemKind.Setup) throw new UsageException("IzzyBlazor's setup runs with izzy init.");
        if (item.Manifest.Kind.MakesProject())
            throw new UsageException($"{item.Manifest.Id} makes a new project: {item.Manifest.NewCommand()} -n <name>.");
        if (!crud && item.Manifest.Id == "crud") throw new UsageException("Usage: izzy add crud <Model>, such as izzy add crud Customer.");
        var project = WithVersion(ProjectInfo.FromProject(FindProject(args.Take("project"))));
        var host = Path.Combine(project.Directory!, project.Host, project.Name + ".csproj");
        if (!ReferencesIzzyBlazor(File.ReadAllText(host)))
            throw new UsageException($"{Path.GetFileName(host)} doesn't reference IzzyBlazor. Run izzy init first.");
        var at = Placement(args.Take("at"), project);
        var flags = Flags(args);
        var settings = Settings(item.Manifest, args);
        // A block goes in a .razor file the app has, where markup can go: not in its C#, nor in a tag's attributes.
        if (item.Manifest.Inserts.Any(i => i.Place))
        {
            if (at is not null)
            {
                RazorFile(at.Path);
                var page = project.ReadFile(at.Path) ?? throw new UsageException($"{at.Path} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
                try
                {
                    if (RazorPage.NoMarkupAt(page, at.Path, Inserts.AtLine(page, at.Path, at.Line, "").Offset, $"{at.Line}") is { } refusal) throw new UsageException(refusal);
                }
                catch (GenerationException e) { throw new UsageException(e.Message); }
            }
            else if (settings.GetValueOrDefault("Into") is { Length: > 0 } into)
            {
                RazorFile(into);
                if (project.ReadFile(Pages.InApp(project, into.Replace('\\', '/'))) is null)
                    throw new UsageException($"{into} isn't in the project. Give --into a page's path from the project's folder, such as Components/Pages/Home.razor.");
            }
        }
        var notes = new List<string>();
        var written = new List<string>();
        var onDisk = project.ReadFile;
        if (crud)
        {
            if (part is not null)
            {
                settings["Mode"] = "Pages";
                settings["Part"] = part;
            }
            var models = args.Words.Skip(2).ToList();
            var picked = CrudFields(settings, models);
            var navIcons = CrudIcons(settings, models);
            if (models.Count > 1 && !HasPro)
            {
                error.WriteLine("Pages for several models in one run come with IzzyBlazor Pro. Without it, run izzy add crud once for each model. If your account has Pro, run izzy login.");
                return 3;
            }
            var words = CrudWords(settings, models);
            var searched = CrudFields(settings, models, "Search", "search");
            var filtered = CrudFields(settings, models, "Filters", "filters");
            if (picked.Count > 0 && !HasPro)
            {
                error.WriteLine("Choosing the columns (--fields) comes with IzzyBlazor Pro. Without it, crud shows every column it can, and the pages are yours to change. If your account has Pro, run izzy login.");
                return 3;
            }
            // Turning the search off is free; picking its columns, and the filters, is Pro.
            if (!HasPro && (searched.Values.Any(s => !s.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)) || filtered.Count > 0))
            {
                error.WriteLine($"Choosing the {(filtered.Count > 0 ? "filters (--filters)" : "search's columns (--search)")} comes with IzzyBlazor Pro. {(filtered.Count > 0 ? "Without it, crud filters the list's status and main date, and --filter-style sets where the filters go." : "Without it, crud searches the record's name and the list's text, and --search none turns the search off.")} If your account has Pro, run izzy login.");
                return 3;
            }
            // Each model's picks, by the setting they go in.
            var picks = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            var views = CrudFields(settings, models, "Views", "views");
            var bulk = CrudFields(settings, models, "Bulk", "bulk");
            var board = CrudFields(settings, models, "Board", "board");
            var boardAsk = CrudFields(settings, models, "BoardAsk", "board-ask");
            var boardCard = CrudFields(settings, models, "BoardCard", "board-card");
            if (!HasPro && board.Count + boardAsk.Count + boardCard.Count > 0)
            {
                error.WriteLine("The list as a board (--board) comes with IzzyBlazor Pro, on the list of --mode pages. If your account has Pro, run izzy login.");
                return 3;
            }
            if (!HasPro && views.Count + bulk.Count > 0)
            {
                error.WriteLine("The list's views (--views) and bulk actions (--bulk) come with IzzyBlazor Pro, on the list of --mode pages. If your account has Pro, run izzy login.");
                return 3;
            }
            var import = CrudFields(settings, models, "Import", "import");
            if (!HasPro && import.Count > 0)
            {
                error.WriteLine("Importing a CSV file (--import) comes with IzzyBlazor Pro. If your account has Pro, run izzy login.");
                return 3;
            }
            foreach (var (key, values) in new[] { ("Import", import), ("Columns", picked), ("Search", searched), ("Filters", filtered), ("Views", views), ("Bulk", bulk), ("Board", board), ("BoardAsk", boardAsk), ("BoardCard", boardCard) }.Concat(words.Select(w => (w.Key, w.Value))))
                foreach (var (model, value) in values)
                    (picks.TryGetValue(model, out var own) ? own : picks[model] = [])[key] = value;
            if (models.Count > 1) return AddCrudModels(item, project, models, settings, picks, navIcons, flags);
            foreach (var (key, value) in picks.Values.SingleOrDefault() ?? []) settings[key] = value;
            if (navIcons.Count > 0) settings["Icon"] = navIcons.Values.Single();
            if (sample) project = CrudSample.In(project, item, settings);
            project = Crud.Prepare(project, models[0], settings, notes, written, Plan == ItemTier.Pro);
        }
        // A component named as one of the library's makes its tag mean two things on every page that has both.
        if (made == "razor" && settings.FirstOrDefault(kv => kv.Key.Equals("Name", StringComparison.OrdinalIgnoreCase)).Value is { } razorName && Library.Options(razorName) is not null)
            throw new UsageException($"{razorName} is an IzzyBlazor component's name. Choose another --name.");
        // izzy add layout dashboard-focus --name Sales: a new page too, with cards arranged in it.
        var layout = item.Manifest.Kind == ItemKind.Layout ? item.Manifest.Id : null;
        if (made is not null || layout is not null) project = Pages.Prepare(project, made != "razor", settings, notes, layout);
        // The sample's model is read as if it were there, and written since it isn't.
        var changes = Generator.Generate(item, settings, sample ? project with { ReadFile = onDisk } : project, at, BlockMerge(project), flags.Overwrite);
        if (item.Manifest.Id == "crud") changes = PostgresDates.Add(WithRecordPermissions(WithAudited(WithImport(changes, item, settings, project, notes, flags.Overwrite), project, notes), project, notes), project, notes);
        // What was made is said by the run that makes it, not by one that changes nothing.
        if (changes.Creates.Count > 0 || changes.Inserts.Count > 0 || changes.Packages.Count > 0) notes.InsertRange(0, written);
        if (notes.Count > 0)
            changes = new Changeset
            {
                Creates = changes.Creates, Inserts = changes.Inserts, Packages = changes.Packages, Conflicts = changes.Conflicts,
                Warnings = [.. notes, .. changes.Warnings], Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
            };
        return Finish(item, changes, project, project.Directory!, existing: true, flags);
    }

    // izzy add crud --import on pages made before without it: the import's lines go into the files that are there.
    Changeset WithImport(Changeset changes, ItemDefinition item, Dictionary<string, string> settings, ProjectInfo project, List<string> notes, bool overwrite)
    {
        if (overwrite || changes.Conflicts.Count == 0 || project.Facts.GetValueOrDefault("ImportAdded") is not true) return changes;
        var facts = new Dictionary<string, object>(project.Facts) { ["HasImport"] = false, ["StoreImports"] = project.Facts["OthersImport"] };
        return Crud.WithImportAdded(changes, Generator.Generate(item, settings, project with { Facts = facts }, null, BlockMerge(project)), project, (string)project.Facts["ImportRoute"], notes);
    }

    // izzy add crud in an app with the audit log: the model it makes pages for is logged too, [Audited] on it (or on a
    // pulled model's partial), linked to its record page.
    // An EF store's context the log doesn't watch yet (a second connection's, pulled after the log) gets its interceptor.
    static Changeset WithAudited(Changeset changes, ProjectInfo project, List<string> notes)
    {
        if (!AppAuditLog.In(project) || !project.Tokens.TryGetValue("AuditedModel", out var model)) return changes;
        var audited = AppAuditLog.AuditOne(project, model, project.Tokens.GetValueOrDefault("AuditedPage") is { Length: > 0 } page ? page : null, notes);
        var intercept = project.Tokens.GetValueOrDefault("Context") is { Length: > 0 } context ? AppAuditLog.InterceptOne(project, context, notes) : null;
        if (audited is null && intercept is null) return changes;
        List<FileCreate> creates = [.. changes.Creates];
        List<TextInsert> inserts = [.. changes.Inserts];
        if (audited is var (path, text))
        {
            if (creates.FindIndex(c => c.Path == path) is >= 0 and var made) creates[made] = creates[made] with { Text = text };
            else if (project.ReadFile(path) is { } original) inserts.Add(AppSettings.Replace(path, original, text));
            else creates.Add(new FileCreate(path, text, null));
        }
        if (intercept is not null) inserts.Add(intercept);
        return new Changeset
        {
            Creates = creates, Inserts = inserts,
            Packages = changes.Packages, Conflicts = changes.Conflicts, Warnings = changes.Warnings, Deletes = changes.Deletes,
            Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }

    // izzy add crud in an app with the Roles page: the model's permissions (Customers.View, .Add, …) in Policies.cs,
    // which the pages ask for; Admin has them, and the Roles page gives them to other roles.
    static Changeset WithRecordPermissions(Changeset changes, ProjectInfo project, List<string> notes)
    {
        if (project.Tokens.GetValueOrDefault("PermissionsOf") is not { Length: > 0 } prefix) return changes;
        var policies = AppPolicies.Read(project);
        var added = new List<string>();
        var text = AppPolicies.WithRecordPermissions(policies, prefix, project.Tokens["PermissionsRecord"], project.Tokens["PermissionActions"].Split(','), added);
        if (added.Count == 0) return changes;
        notes.Add($"The pages ask for {string.Join(", ", added)} ({policies.Path}). Admin has {(added.Count == 1 ? "it" : "them")}: give {(added.Count == 1 ? "it" : "them")} to other roles on the Roles page (/{AppRoles.Route}).");
        return new Changeset
        {
            Creates = changes.Creates, Inserts = [.. changes.Inserts, AppSettings.Replace(policies.Path, policies.Text!, text)],
            Packages = changes.Packages, Conflicts = changes.Conflicts, Warnings = changes.Warnings, Deletes = changes.Deletes,
            Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }

    // --fields Order=OrderDate,Customer,Total, once a model: each model's columns, by its name as given (Order, or
    // Shop.Order). With one model the name can be left out (--fields OrderDate,Total). Taken out of the settings.
    // --search and --filters name columns the same way.
    static Dictionary<string, string> CrudFields(Dictionary<string, string> settings, List<string> models, string key = "Columns", string option = "fields")
    {
        var picked = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!settings.Remove(key, out var given)) return picked;
        static string Simple(string name) => name[(name.LastIndexOf('.') + 1)..];
        foreach (var line in given.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = line.IndexOf('=');
            // A view is Name=Field:value itself, so only a model's name before the = is the model.
            if (key == "Views" && equals >= 0 && !models.Any(m => Simple(m).Equals(Simple(line[..equals].Trim()), StringComparison.OrdinalIgnoreCase))) equals = -1;
            string model;
            if (equals < 0)
            {
                if (models.Count > 1) throw new UsageException($"--{option} names its model when there are several: --{option} {Simple(models[0])}={line}.");
                model = models[0];
            }
            else
            {
                var named = line[..equals].Trim();
                model = models.FirstOrDefault(m => m.Equals(named, StringComparison.OrdinalIgnoreCase) || Simple(m).Equals(Simple(named), StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException($"--{option} {named}=…: {named} isn't one of the models this run makes pages for ({string.Join(", ", models)}).");
            }
            var columns = (equals < 0 ? line : line[(equals + 1)..]).Trim();
            if (columns.Length == 0) throw new UsageException($"--{option} {Simple(model)}= chooses no columns: give them with commas, such as --{option} {Simple(model)}=Name,Email.");
            picked[model] = picked.TryGetValue(model, out var earlier) ? earlier + "," + columns : columns;
        }
        return picked;
    }

    // --name, --route, --singular and --plural: with several models each names its model (--route Deal=sales/deals, given
    // once a model or with commas), by setting and then model; with one model a bare value (or Model=value), left in the
    // settings. Taken out of the settings when there are several.
    static Dictionary<string, Dictionary<string, string>> CrudWords(Dictionary<string, string> settings, List<string> models)
    {
        var words = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        static string Simple(string name) => name[(name.LastIndexOf('.') + 1)..];
        foreach (var (key, option) in new[] { ("Name", "name"), ("Route", "route"), ("Singular", "singular"), ("Plural", "plural") })
        {
            if (!settings.TryGetValue(key, out var given)) continue;
            var lines = given.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (models.Count == 1)
            {
                var only = lines.Select(l => l.IndexOf('=') is var i and > 0 && Simple(models[0]).Equals(Simple(l[..i].Trim()), StringComparison.OrdinalIgnoreCase) ? l[(i + 1)..].Trim() : l)
                    .Distinct(StringComparer.Ordinal).ToList();
                if (only.Count > 1) throw new UsageException($"--{option} is given twice: {string.Join(" and ", only)}.");
                settings[key] = only.FirstOrDefault() ?? "";
                continue;
            }
            settings.Remove(key);
            var byModel = words[key] = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in lines.SelectMany(l => l.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
            {
                var equals = pair.IndexOf('=');
                if (equals < 0) throw new UsageException($"--{option} names its model when there are several: --{option} {Simple(models[0])}={pair}.");
                var named = pair[..equals].Trim();
                var model = models.FirstOrDefault(m => m.Equals(named, StringComparison.OrdinalIgnoreCase) || Simple(m).Equals(Simple(named), StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException($"--{option} {named}=…: {named} isn't one of the models this run makes pages for ({string.Join(", ", models)}).");
                var value = pair[(equals + 1)..].Trim();
                if (value.Length == 0) throw new UsageException($"--{option} {Simple(model)}= gives no value: such as --{option} {Simple(model)}={(key == "Route" ? "sales/" + Crud.Kebab(Crud.Plural(Simple(model))) : Crud.Plural(Simple(model)))}.");
                if (byModel.TryGetValue(model, out var earlier) && earlier != value) throw new UsageException($"--{option} gives {Simple(model)} two values, {earlier} and {value}.");
                byModel[model] = value;
            }
        }
        return words;
    }

    // --icon Users, or Customer=Users,Order=ShoppingCart: each model's nav icon, as the library writes it
    // (Lucide.Users), checked against the library's icons. Taken out of the settings.
    Dictionary<string, string> CrudIcons(Dictionary<string, string> settings, List<string> models)
    {
        var icons = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!settings.Remove("Icon", out var given) || given.Trim().Length == 0) return icons;
        static string Simple(string name) => name[(name.LastIndexOf('.') + 1)..];
        List<LibraryIcon>? known = null;
        try { known = [.. LoadTheme().Icons.Sets.SelectMany(s => s.Icons)]; }
        catch (UsageException) { }
        foreach (var pair in given.Split([',', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            string model;
            if (equals < 0)
            {
                if (models.Count > 1) throw new UsageException($"--icon names its model when there are several: --icon {Simple(models[0])}={pair}.");
                model = models[0];
            }
            else
            {
                var named = pair[..equals].Trim();
                model = models.FirstOrDefault(m => m.Equals(named, StringComparison.OrdinalIgnoreCase) || Simple(m).Equals(Simple(named), StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException($"--icon {named}=…: {named} isn't one of the models this run makes pages for ({string.Join(", ", models)}).");
            }
            var word = (equals < 0 ? pair : pair[(equals + 1)..]).Trim();
            if (word.Length == 0) throw new UsageException($"--icon {Simple(model)}= names no icon: give one, such as --icon {Simple(model)}=Users.");
            var write = word.Contains('.') ? word : "Lucide." + word;
            if (known is not null)
            {
                write = known.FirstOrDefault(i => i.Write.Equals(write, StringComparison.OrdinalIgnoreCase))?.Write
                    ?? throw new UsageException($"IzzyBlazor has no icon {word}."
                        + (LibraryIcons.Search(known, word[(word.LastIndexOf('.') + 1)..]).Take(5).Select(i => i.Write).ToList() is { Count: > 0 } near ? $" Near it: {string.Join(", ", near)}." : "")
                        + " izzy list icons <word> finds one.");
            }
            if (icons.TryGetValue(model, out var earlier) && earlier != write) throw new UsageException($"--icon gives {Simple(model)} two icons, {earlier} and {write}.");
            icons[model] = write;
        }
        return icons;
    }

    // izzy add crud Customer Order (Pro): each model's pages, made one after another against the app as the models
    // before left it, checked together, written together. The shared options apply to every model; the ones that
    // name one set of pages (--name, --route, --singular, --plural) don't. Each model's set is recorded on its own.
    int AddCrudModels(ItemDefinition item, ProjectInfo project, List<string> models, Dictionary<string, string> settings, Dictionary<string, Dictionary<string, string>> picks,
        Dictionary<string, string> navIcons, (bool Json, bool DryRun, bool Diff, bool Overwrite) flags)
    {
        static string Simple(string name) => name[(name.LastIndexOf('.') + 1)..];
        if (models.GroupBy(m => Simple(m), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new UsageException($"{twice.Key} is named twice.");

        // The sets this run makes, as if recorded already: a model's pages link to another's made in the same run
        // (an order's customer to its page, a customer's orders to their list).
        JsonObject root;
        try
        {
            root = JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}") as JsonObject ?? [];
        }
        catch (JsonException)
        {
            root = [];
        }
        if (root["items"] is not JsonArray items) root["items"] = items = [];
        // A set made before keeps its mode unless one is given, as a run for one model does.
        var mode = settings.GetValueOrDefault("Mode");
        foreach (var model in models.Select(Simple))
        {
            var own = picks.FirstOrDefault(p => Simple(p.Key) == model).Value;
            var name = own?.GetValueOrDefault("Name") ?? Crud.Plural(model);
            var set = items.OfType<JsonObject>().FirstOrDefault(i => (string?)i["id"] == "crud" && (string?)i["settings"]?["Model"] == model && (string?)i["settings"]?["Name"] == name)?["settings"] as JsonObject;
            if (set is null) items.Add(new JsonObject { ["id"] = "crud", ["settings"] = set = new JsonObject { ["Model"] = model, ["Name"] = name, ["Planned"] = true } });
            else set["Before"] = set.DeepClone();
            set["Mode"] = mode ?? set["Mode"]?.ToString() ?? "Grid";
            if (own?.GetValueOrDefault("Route") is { } route) set["Route"] = route.Trim('/');
            else set["Route"] ??= Crud.Kebab(name);
            if (settings.GetValueOrDefault("Actions") is { } actions) set["Actions"] = string.Join(",", Crud.ParseActions(actions));
            if (picks.FirstOrDefault(p => Simple(p.Key) == model).Value?.GetValueOrDefault("Columns") is { } columns)
                set["Columns"] = new JsonArray([.. columns.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(c => (JsonNode)c)]);
        }
        var planned = root.ToJsonString();
        var current = project with { ReadFile = path => path == ".izzy/items.json" ? planned : project.ReadFile(path) };

        var notes = new Dictionary<string, List<string>>();
        var written = new Dictionary<string, List<string>>();
        var warnings = new Dictionary<string, IReadOnlyList<string>>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var made = new Dictionary<string, Changeset>();
        var preparedOf = new Dictionary<string, ProjectInfo>();
        // The last model first: each one's nav link goes in at the top of the menu, so they end in the order given.
        foreach (var model in Enumerable.Reverse(models))
        {
            var own = new Dictionary<string, string>(settings, StringComparer.Ordinal);
            foreach (var (key, value) in picks.GetValueOrDefault(model) ?? []) own[key] = value;
            if (navIcons.TryGetValue(model, out var navIcon)) own["Icon"] = navIcon;
            var prepared = Crud.Prepare(current, model, own, notes[model] = [], written[model] = [], Plan == ItemTier.Pro, used);
            var changes = PostgresDates.Add(WithAudited(WithImport(Generator.Generate(item, own, prepared, null, BlockMerge(prepared)), item, own, prepared, notes[model], flags.Overwrite), prepared, notes[model]), prepared, notes[model]);
            made[model] = changes;
            preparedOf[model] = prepared;
            warnings[model] = changes.Warnings;
            // The next model is made against the files as this one leaves them.
            var before = current;
            var creates = changes.Creates.Where(c => c.Text is not null).ToDictionary(c => c.Path, c => c.Text!);
            var inserted = changes.Inserts.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.ToList());
            current = current with
            {
                ReadFile = path => creates.TryGetValue(path, out var text) ? text
                    : inserted.TryGetValue(path, out var group) && before.ReadFile(path) is { } original ? ChangesetWriter.Merge(original, group) : before.ReadFile(path),
            };
        }
        // The models' permissions in the order given (the Roles page's Records rows), so after the pages, which went
        // in last first.
        foreach (var model in models)
        {
            var before = current;
            var withPermissions = WithRecordPermissions(made[model], preparedOf[model] with { ReadFile = before.ReadFile }, notes[model]);
            var extra = withPermissions.Inserts.Skip(made[model].Inserts.Count).GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.ToList());
            made[model] = withPermissions;
            if (extra.Count > 0)
                current = current with
                {
                    ReadFile = path => extra.TryGetValue(path, out var group) && before.ReadFile(path) is { } original ? ChangesetWriter.Merge(original, group) : before.ReadFile(path),
                };
        }
        if (settings.GetValueOrDefault("Display") is { } display)
            foreach (var pair in display.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (Simple(pair.Split('=')[0].Trim()) is var target && !used.Contains(target))
                    throw new UsageException($"--display {pair}: none of {string.Join(", ", models)} links to {target}.");

        // One changeset: each file as the last model left it, a file already in the app changed once from how it is now.
        var ordered = models.Select(m => made[m]).ToList();
        var creates2 = new Dictionary<string, FileCreate>(StringComparer.Ordinal);
        foreach (var c in ordered.SelectMany(m => m.Creates)) creates2[c.Path] = c;
        var inserts = new List<TextInsert>();
        foreach (var path in ordered.SelectMany(m => m.Inserts).Select(i => i.Path).Distinct())
        {
            var final = current.ReadFile(path) ?? "";
            if (creates2.TryGetValue(path, out var create)) creates2[path] = create with { Text = final };
            else inserts.Add(AppSettings.Replace(path, project.ReadFile(path) ?? "", final));
        }
        var any = creates2.Count > 0 || inserts.Count > 0;
        var combined = new Changeset
        {
            Creates = [.. creates2.Values.OrderBy(c => c.Path, StringComparer.Ordinal)],
            Inserts = inserts,
            Packages = [.. ordered.SelectMany(m => m.Packages).DistinctBy(p => (p.Project, p.Id))],
            Conflicts = [.. ordered.SelectMany(m => m.Conflicts).Distinct()],
            Warnings = [.. any ? models.SelectMany(m => written[m]) : [], .. models.SelectMany(m => notes[m]), .. models.SelectMany(m => warnings[m]).Distinct()],
        };
        return Finish(item, combined, project, project.Directory!, existing: true, flags, ordered);
    }

    // izzy color add promo --light #7c3aed: the app's own color, as the Tokens docs describe it. What isn't given
    // is worked out by the library's BrandPalette: the dark fill, and the text on each.
    int AddToken(Args args)
    {
        const string usage = "izzy color add <name> --light <color> [--dark <color>] [--on <color>[,<dark color>]] [--types accent,color]";
        // A name with a space, unquoted, arrives as two words: the name's rule says what's wrong, not the usage.
        if (args.Words.Count > 3) AppTokens.CheckName(string.Join(' ', args.Words.Skip(2)));
        Words(args, 3, usage);
        var name = args.Words[2];
        AppTokens.CheckName(name);
        _projectFolder = args.Take("project");
        var light = args.Take("light") ?? throw new UsageException($"Give the token's color: --light, such as --light #7c3aed. Usage: {usage}");
        var dark = args.Take("dark");
        var on = args.Take("on")?.Split(',', StringSplitOptions.TrimEntries);
        var types = (args.Take("types") ?? "accent,color").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => t.ToLowerInvariant()).ToList();
        var flags = Flags(args);
        NoSettings(args);
        if (types.FirstOrDefault(t => t is not ("accent" or "color")) is { } wrong) throw new UsageException($"--types takes accent, color or both (accent,color), not \"{wrong}\".");
        if (on is { Length: > 2 }) throw new UsageException("--on takes one color, or the light and the dark one: --on #ffffff,#1e1b4b.");
        var project = AppProject();
        var library = Library.HasTokens ? Library : Components.Load(Path.Combine(AppContext.BaseDirectory, "components.json"));
        if (library.TokenNames.Contains($"--ib-color-{name}") || library.TokenNames.Contains($"--ib-color-on-{name}"))
            throw new UsageException($"--ib-color-{name} is the library's. Choose another name, or set the library's variable in your stylesheet.");

        foreach (var color in new[] { light, dark }.Concat(on ?? []).OfType<string>())
            if (!AppTokens.IsHex(color) && !Regex.IsMatch(color, @"^[\w#%.,()/ -]+$")) throw new UsageException($"\"{color}\" isn't a CSS color izzy can write.");
        var warnings = new List<string>();
        string Hex(string c) => AppTokens.IsHex(c) ? c.ToLowerInvariant() : c;
        light = Hex(light);
        LibraryTheme? theme = null;
        (string Fill, string OnFill, string DarkFill, string DarkOnFill) Palette(string hex) => (theme ??= LoadTheme()).Palette(hex);
        if ((dark is null || on is null) && !AppTokens.IsHex(light))
            throw new UsageException("izzy works out the dark color and the text on it from a hex color (--light #7c3aed). For another CSS color, give --dark and --on too.");
        var derived = dark is null || on is null ? AppTokens.WorkedOut(light, dark is null ? null : Hex(dark), Palette) : default;
        // The palette keeps a color that already shows on the dark surface (3:1), as it does the brand color:
        // said, so the same color in both modes doesn't look like a step left out.
        if (dark is null && derived.Dark == light)
            warnings.Add($"Dark mode uses {light} too: it already shows on the dark surface, as the brand color would. Give --dark for another.");
        dark = dark is null ? derived.Dark : Hex(dark);
        var onLight = on is { Length: > 0 } ? Hex(on[0]) : derived.OnLight;
        var onDark = on is { Length: 2 } ? Hex(on[1]) : on is { Length: 1 } ? onLight : derived.OnDark;
        foreach (var (fill, text, scheme) in new[] { (light, onLight, "light"), (dark, onDark, "dark") })
            if (AppTokens.Contrast(fill, text) is { } ratio && ratio < 4.5)
                warnings.Add($"Text on {fill} ({text}) is {ratio.ToString("0.0", CultureInfo.InvariantCulture)}:1 in {scheme} mode, under the 4.5:1 text needs."
                    + (on is null && AppTokens.IsHex(fill) && Palette(fill).Fill is var nearest && nearest != fill ? $" {nearest} is the nearest that reaches it." : ""));
        var changes = AppTokens.Add(project, name, new AppTokens.Colors(light, dark, onLight, onDark), types.Contains("accent"), types.Contains("color"), warnings);
        return Edited(changes, project, flags, stdin: false);
    }

    // izzy color rename promo offer, izzy color remove promo: the app's own token, wherever it has it.
    int ChangeToken(Args args)
    {
        var rename = args.Words[0] == "rename";
        var usage = rename ? "izzy color rename <name> <new name>" : "izzy color remove <name>";
        if (args.Words.Count < 2 || !args.Words[1].Equals("token", StringComparison.OrdinalIgnoreCase)) throw new UsageException($"Usage: {usage}");
        Words(args, rename ? 4 : 3, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        AppTokens.CheckName(args.Words[2]);
        if (rename) AppTokens.CheckName(args.Words[3], "The new name");
        var project = AppProject();
        if (rename)
        {
            var library = Library.HasTokens ? Library : Components.Load(Path.Combine(AppContext.BaseDirectory, "components.json"));
            var to = args.Words[3];
            if (library.TokenNames.Contains($"--ib-color-{to}") || library.TokenNames.Contains($"--ib-color-on-{to}"))
                throw new UsageException($"--ib-color-{to} is the library's. Choose another name.");
        }
        Changeset changes;
        try
        {
            changes = rename ? AppTokens.Rename(project, args.Words[2], args.Words[3]) : AppTokens.Remove(project, args.Words[2]);
        }
        catch (TokenInUseException e)
        {
            // Its own exit code, and with --json the places on standard output, so a front end can offer them.
            if (flags.Json)
                Print(new JsonObject
                {
                    ["removed"] = false, ["reason"] = "in-use", ["message"] = e.Message,
                    ["uses"] = new JsonArray(e.Uses.Select(u => (JsonNode)new JsonObject { ["path"] = u.Path, ["line"] = u.Line, ["column"] = u.Column, ["text"] = u.Text }).ToArray()),
                });
            error.WriteLine(e.Message);
            return 7;
        }
        return Edited(changes, project, flags, stdin: false);
    }

    // The app in this folder (or --project), which must use IzzyBlazor.
    ProjectInfo AppProject()
    {
        var project = ProjectInfo.FromProject(FindProject(_projectFolder));
        var host = Path.Combine(project.Directory!, project.Host, project.Name + ".csproj");
        if (!ReferencesIzzyBlazor(File.ReadAllText(host)))
            throw new UsageException($"{Path.GetFileName(host)} doesn't reference IzzyBlazor. Run izzy init first.");
        return WithVersion(project);
    }

    // izzy capabilities --json: the commands, options and plans of this izzy, and the contract it keeps with front ends.
    int Capabilities(Args args)
    {
        Words(args, 1, "izzy capabilities --json");
        if (!args.Switch("json")) throw new UsageException("izzy capabilities answers as data: izzy capabilities --json.");
        NoSettings(args);
        Print(Commands.Capabilities(Generator.IzzyBlazorVersion));
        return 0;
    }

    // izzy list tokens: the library's CSS variables (the public ones by group, with their light and dark values,
    // then the internal ones by name) and IzzyTheme's settings, from the app's own version of the library.
    int DescribeTokens(Args args)
    {
        Words(args, 2, "izzy list tokens [--json] [--project <path>]");
        var json = args.Switch("json");
        var folder = _projectFolder = args.Take("project");
        NoSettings(args);
        var library = Library.HasTokens ? Library : ToolLibrary("tokens");
        var renames = ReleaseChanges.Load(ReleaseChanges.Beside).Variables(library.Version);
        var tokens = library.Tokens(renames).ToList();
        if (json)
        {
            var theme = library.Describe(library.Find("IzzyTheme"))["parameters"]!.DeepClone().AsObject();
            foreach (var (name, property) in theme["properties"]!.AsObject()) property!["x-option"] = Kebab(name);
            Print(new JsonObject
            {
                ["version"] = library.Version,
                ["source"] = library.Source,
                ["projectVersion"] = ProjectVersion(folder),
                ["groups"] = new JsonArray(tokens.Select(t => (string?)t["group"]).OfType<string>().Distinct().Select(g => (JsonNode)g).ToArray()),
                ["tokens"] = new JsonArray(tokens.Select(t => (JsonNode)t).ToArray()),
                ["renamed"] = new JsonArray(renames.Select(r => (JsonNode)r.Json()).ToArray()),
                // The types that take Token("name"), so an app's own color can be one: Accent and Color.
                ["tokenTypes"] = new JsonArray((library.TokenTypes.Count > 0 ? library.TokenTypes.Keys.ToArray() : ["Accent", "Color"]).Select(t => (JsonNode)t).ToArray()),
                ["theme"] = theme,
            });
            return 0;
        }
        foreach (var group in tokens.Where(t => (bool)t["public"]!).GroupBy(t => (string)t["group"]!))
        {
            output.WriteLine($"{group.Key}:");
            foreach (var t in group)
            {
                var value = (string?)t["light"] is { } light ? light == (string?)t["dark"] ? light : $"{light} | dark {(string?)t["dark"]}" : (string?)t["default"] is { } d ? $"default {d}" : null;
                output.WriteLine($"  {(string)t["name"]!}{(value is null ? "" : "  " + value)}");
                if ((string?)t["description"] is { } description) output.WriteLine($"      {description}");
            }
            output.WriteLine();
        }
        output.WriteLine($"Any other --ib-* variable ({tokens.Count(t => !(bool)t["public"]!)} in IzzyBlazor {library.Version}) is internal and may change. izzy theme vars lists IzzyTheme's settings.");
        return 0;
    }

    // izzy list icons pencil --set lucide: the icons an IconData option takes, found by name and keyword, from
    // the app's own library (else this izzy's). Without a word or a set it lists the sets; --json gives each icon's SVG.
    int DescribeIcons(Args args)
    {
        const string usage = "izzy list icons [<word>] [--set <id>] [--project <path>] [--json]";
        if (args.Words.Count < 2) throw new UsageException($"Usage: {usage}");
        var word = args.Words.Count > 2 ? string.Join(' ', args.Words.Skip(2)) : null;
        var json = args.Switch("json");
        var setId = args.Take("set");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var library = LoadTheme();
        var sets = library.Icons.Sets;
        var chosen = setId is null ? sets
            : sets.Where(s => s.Id.Equals(setId, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } one ? one
            : throw new UsageException($"No icon set \"{setId}\" in IzzyBlazor {library.Version}. The sets: {string.Join(", ", sets.Select(s => s.Id))}.");
        var icons = chosen.SelectMany(s => s.Icons);
        if (word is not null) icons = LibraryIcons.Search(icons, word);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = library.Version,
                ["source"] = library.Source,
                ["sets"] = new JsonArray(sets.Select(s => (JsonNode)LibraryIcons.Json(s)).ToArray()),
                ["icons"] = new JsonArray(icons.Select(i => (JsonNode)LibraryIcons.Json(i)).ToArray()),
            });
            return 0;
        }
        if (word is null && setId is null)
        {
            var width = sets.Max(s => s.Id.Length) + 2;
            foreach (var s in sets)
                output.WriteLine($"{s.Id.PadRight(width)}{s.Icons.Count:N0} {(s.Current is null ? "logos" : "icons")}, {s.License}{(s.Current == true ? ". IzzyBlazor's components draw theirs from it." : s.Note is null ? "." : ". " + s.Note.Split(':')[0] + ".")}");
            output.WriteLine();
            output.WriteLine("izzy list icons <word> finds icons by name and keyword; --set <id> lists one set. Write one as Lucide.Pencil.");
            return 0;
        }
        var found = icons.ToList();
        if (found.Count == 0) output.WriteLine($"No icon matches \"{word}\".");
        foreach (var icon in found) output.WriteLine(icon.Write);
        return 0;
    }

    // izzy color add --help --json: color add's settings, as describe gives a catalog item's, so a form follows izzy.
    int DescribeToken(Args args)
    {
        Words(args, 2, "izzy color add --help --json [--json]");
        var json = args.Switch("json");
        NoSettings(args);
        JsonObject Setting(string option, string title, string description, string? format = null, string? priority = null)
        {
            var o = new JsonObject { ["type"] = "string", ["default"] = "", ["x-option"] = option, ["title"] = title, ["description"] = description };
            if (format is not null) o["x-format"] = format;
            if (priority is not null) o["x-priority"] = priority;
            return o;
        }
        var name = Setting("", "Name", "Lowercase letters, digits and dashes, starting with a letter, such as promo or sale-green: --ib-color-<name> and a member named for it. Not one of the library's colors.", priority: "important");
        name["pattern"] = "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$";
        name["x-positional"] = true;
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["required"] = new JsonArray("Name", "Light"),
            ["properties"] = new JsonObject
            {
                ["Name"] = name,
                ["Light"] = Setting("light", "Color", "The color in light mode, as a hex color such as #c2410c. From a hex color izzy works out what isn't given.", "color", "important"),
                ["Dark"] = Setting("dark", "Dark mode color", "Empty: worked out from the color, lifted until it shows on the dark surface (a color that already shows stays the same)."),
                ["On"] = Setting("on", "Text on it", "Empty: worked out for 4.5:1 contrast. One color for both modes, or the light and the dark one: #ffffff,#1c0a00."),
                ["Types"] = new JsonObject
                {
                    ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("accent", "color") },
                    ["default"] = new JsonArray("accent", "color"), ["x-option"] = "types", ["title"] = "Use as",
                    ["description"] = "accent makes it an Accent member (a button's or badge's color), color a Color member (a text or background color).",
                },
            },
        };
        if (json)
        {
            Print(new JsonObject
            {
                ["id"] = "token", ["name"] = "Color", ["kind"] = "token", ["tier"] = "free",
                ["summary"] = "The app's own color: a CSS variable for light and dark mode, the text on it, and Accent and Color members.",
                ["parameters"] = schema,
            });
            return 0;
        }
        output.WriteLine("Color (token)");
        output.WriteLine("The app's own color: a CSS variable for light and dark mode, the text on it, and Accent and Color members.");
        output.WriteLine();
        output.WriteLine("izzy color add <name> --light <color> [--dark <color>] [--on <color>[,<dark color>]] [--types accent,color]");
        return 0;
    }

    // This izzy's own data, for what an app's package predates, with a line saying so.
    Components ToolLibrary(string what)
    {
        var own = Components.Load(Path.Combine(AppContext.BaseDirectory, "components.json"));
        error.WriteLine($"IzzyBlazor {Library.Version} has no {what} data: using this izzy's ({own.Version}).");
        return own;
    }

    static string Kebab(string name) => Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();

    // izzy show component Button: its options, content and events. --all --json is every component and
    // part in one answer, for an editor's inspector to keep.
    int DescribeComponent(Args args)
    {
        const string usage = "izzy show component <Name> [--json], or izzy show component --all --json";
        var json = args.Switch("json");
        if (args.Switch("all"))
        {
            Words(args, 2, usage);
            if (!json) throw new UsageException("--all answers as data: izzy show component --all --json.");
            var folder = _projectFolder = args.Take("project");
            NoSettings(args);
            Print(new JsonObject
            {
                ["version"] = Library.Version,
                // "package": the app's own IzzyBlazor.Core; "tool": this izzy's copy.
                ["source"] = Library.Source,
                ["projectVersion"] = ProjectVersion(folder),
                ["components"] = new JsonArray(Library.All.Select(c => (JsonNode)Library.Describe(c)).ToArray()),
            });
            return 0;
        }
        Words(args, 3, usage);
        NoSettings(args);
        var component = Library.Find(args.Words[2]);
        var described = Library.Describe(component);
        if (json)
        {
            Print(described);
            return 0;
        }
        var name = (string)component["name"]!;
        output.WriteLine($"{(string)component["displayName"]!}, component{((string?)component["partOf"] is { } parent ? $", part of {(string)Library.Find(parent)["name"]!}" : "")}");
        if ((string?)component["summary"] is { } summary) output.WriteLine(summary);
        if ((string?)component["docs"] is { } docs) output.WriteLine(docs);
        output.WriteLine();
        output.WriteLine("Options:");
        var properties = described["parameters"]!["properties"]!.AsObject();
        var needed = described["parameters"]!["required"]!.AsArray().Select(r => (string)r!).ToHashSet();
        foreach (var (option, value) in properties.Where(p => p.Value!["x-group"] is null))
        {
            var p = value!.AsObject();
            var values = p["enum"] is JsonArray choices ? string.Join(" | ", choices.Select(v => (string)v!)) : (string)p["x-type"]!;
            var start = p["default"] is { } d ? $"  (default {d})" : (string?)p["x-default"] is { } written ? $"  (default {written})" : "";
            output.WriteLine($"  {option}  {values}{(needed.Contains(option) ? "  (required)" : "")}{start}");
            if ((string?)p["description"] is { } description) output.WriteLine($"      {description}");
        }
        foreach (var shared in (component["bases"]?.AsArray() ?? []).Select(b => (string)b!))
            if (Library.BaseOptions(shared).Where(o => properties[o]?["x-group"] is not null).ToList() is { Count: > 0 } options)
                output.WriteLine($"  Shared ({shared}): {string.Join(", ", options)}");
        void Names(string title, string key)
        {
            if (described[key]!.AsArray() is { Count: > 0 } members) output.WriteLine($"{title}: {string.Join(", ", members.Select(m => (string)m!["name"]!))}");
        }
        Names("Content", "slots");
        Names("Events", "events");
        if (described["parts"]!.AsArray() is { Count: > 0 } parts) output.WriteLine($"Parts: {string.Join(", ", parts.Select(p => (string)p!))}");
        if (described["examples"]!.AsArray() is { Count: > 0 } examples)
        {
            output.WriteLine();
            output.WriteLine("Examples:");
            var wide = examples.Max(e => ((string)e!["name"]!).Length);
            foreach (var e in examples) output.WriteLine($"  {((string)e!["name"]!).PadRight(wide)}  {(string)e["title"]!}{((bool)e["interactiveOnly"]! ? " (interactive pages)" : "")}");
        }
        return 0;
    }

    // izzy add component QrCode --at Components/Pages/Ticket.razor:20:9: the component's tag, its required
    // options left empty. At a column it goes into the line; at a line it takes a line of its own. With --stdin
    // the page's text is read from standard input (an editor's buffer, perhaps unsaved) and nothing is written:
    // the changes are the answer.
    int AddComponent(Args args)
    {
        const string usage = "izzy add component <Name> [--type <TParam>=<Type> ...] --at <file>:<line>[:<col>]";
        Words(args, 3, usage);
        var component = Library.Find(args.Words[2]);
        var name = (string)component["name"]!;
        // --type TItem=Deal: a type argument Blazor can't infer, written on the tag (TItem="Deal").
        var typeParameters = (component["typeParameters"]?.AsArray() ?? []).Select(t => (string)t!).ToList();
        var types = new List<(string Name, string Type)>();
        while (args.Take("type") is { } given)
        {
            var equals = given.IndexOf('=');
            var parameter = equals > 0 ? given[..equals].Trim() : "";
            var type = equals > 0 ? given[(equals + 1)..].Trim() : "";
            if (parameter.Length == 0 || type.Length == 0)
                throw new UsageException($"--type is a type parameter and its type, such as --type {typeParameters.FirstOrDefault() ?? "TItem"}=Deal, not \"{given}\".");
            var known = typeParameters.FirstOrDefault(t => t.Equals(parameter, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException(typeParameters.Count == 0 ? $"{name} has no type parameters, so it takes no --type."
                    : $"{name}'s type {(typeParameters.Count == 1 ? "parameter is" : "parameters are")} {string.Join(" and ", typeParameters)}, not {parameter}.");
            if (!Regex.IsMatch(type, @"^[A-Za-z_][\w.]*(<[\w.,\s<>?\[\]]+>)?\??(\[\])?$"))
                throw new UsageException($"--type {known}= is a C# type, such as Deal or Models.Deal, not \"{type}\".");
            if (types.Any(t => t.Name == known)) throw new UsageException($"--type gives {known} twice.");
            types.Add((known, type));
        }
        var stdin = args.Switch("stdin");
        var at = args.Take("at");
        var folder = _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        if (stdin && !flags.Json) throw new UsageException("--stdin answers with the changes as data: add --json.");
        if (flags.Overwrite) throw new UsageException("izzy add component adds to a page and never replaces a file: leave --overwrite out.");

        var required = Library.Parameters(component).Where(p => (bool?)p["required"] == true).Select(p => $" {(string)p["name"]!}=\"\"");
        var content = (component["slots"]?.AsArray() ?? []).Any(s => (string)s!["name"]! == "ChildContent");
        var typed = types.Select(t => $" {t.Name}=\"{t.Type}\"");
        var text = $"<{name}{string.Concat(typed)}{string.Concat(required)}{(content ? $"></{name}>" : " />")}";
        if (at is null)
        {
            if (flags.Json || stdin) throw new UsageException("--json and --stdin give a page's changes: say where with --at <file>:<line>.");
            // Nowhere to put it: shown, as a block with no page is.
            _data.Write(text + "\n");
            error.WriteLine($"{name} isn't placed on a page: add this where it goes, or place it with --at <file>:<line>.");
            return 0;
        }

        var project = ProjectInfo.FromProject(FindProject(folder));
        var host = Path.Combine(project.Directory!, project.Host, project.Name + ".csproj");
        if (!ReferencesIzzyBlazor(File.ReadAllText(host)))
            throw new UsageException($"{Path.GetFileName(host)} doesn't reference IzzyBlazor. Run izzy init first.");
        var (path, line, column) = Position(at, project);
        RazorFile(path);
        var page = stdin ? ReadStdin() : project.ReadFile(path) ?? throw new UsageException($"{path} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
        var inserts = new List<TextInsert>();
        var warnings = new List<string>();
        // Markup goes where markup can: not in the page's C#, nor in a tag's attributes.
        void Markup(int offset)
        {
            if (RazorPage.NoMarkupAt(page, path, offset, column is { } c ? $"{line}:{c}" : $"{line}") is { } refusal) throw new UsageException(refusal);
        }
        if (column is { } col)
        {
            var start = RazorPage.Offset(page, path, line, 1);
            var length = RazorPage.Offset(page, path, line, int.MaxValue / 2) - start;
            if (col > length + 1)
                throw new UsageException($"{path}:{line} has {length} characters, so column {col} is past its end. Give a column from 1 to {length + 1}, or the line alone for a line of its own.");
            var offset = RazorPage.Offset(page, path, line, col);
            Markup(offset);
            inserts.Add(new TextInsert(path, offset, text, Inserts.Hash(page)));
        }
        else
        {
            var (offset, body) = Inserts.AtLine(page, path, line, text);
            Markup(offset);
            inserts.Add(new TextInsert(path, offset, body, Inserts.Hash(page)));
        }
        // A type Blazor may not infer: said, so the person writes it (or runs again with --type).
        var untyped = typeParameters.Where(t => types.All(g => g.Name != t)).ToList();
        if (untyped.Count > 0)
            warnings.Add($"{name} has the type parameter{(untyped.Count == 1 ? "" : "s")} {string.Join(" and ", untyped)}. When Blazor can't infer {(untyped.Count == 1 ? "it" : "them")} from the tag's parameters, write {(untyped.Count == 1 ? "it" : "them")} on the tag ({untyped[0]}=\"Deal\"), or add it with --type {untyped[0]}=<type>.");

        var changes = new Changeset { Creates = [], Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings };
        Expect(changes);
        var write = !flags.DryRun && !stdin;
        if (flags.Diff && !stdin && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json) Print(ChangesetJson(changes, write));
        foreach (var warning in warnings) error.WriteLine($"warning: {warning}");
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (!flags.Json) Summary(changes, "Created", "Changed", "Added package");
        return 0;
    }

    // A block goes on its page as an example does (ExampleInsert): its markup where it's placed, its directives
    // with the page's, its @code in the page's, and a name the page has already (a second use's) numbered.
    PageMerge BlockMerge(ProjectInfo project) => (page, path, offset, source, indent) =>
    {
        // At the end of a page that ends in @code, the markup goes above the code, after the page's own markup.
        var blocks = RazorPage.CodeBlocks(page);
        if (blocks.Count > 0 && offset > blocks[^1].Close && page[(blocks[^1].Close + 1)..].Trim().Length == 0)
        {
            var first = blocks.Count - 1;
            while (first > 0 && page[(blocks[first - 1].Close + 1)..blocks[first].Start].Trim().Length == 0) first--;
            offset = blocks[first].Start == 0 ? 0 : page.LastIndexOf('\n', blocks[first].Start - 1) + 1;
            while (offset >= 2 && page.LastIndexOf('\n', offset - 2) + 1 is var above && page[above..offset].Trim().Length == 0) offset = above;
            indent = "";
        }
        var (inserts, warnings) = ExampleInsert.Place(page, path, offset, source, Imports(project, path), Library, project.ReadFile(path + ".cs"), indent: indent, spaced: true);
        return (inserts, warnings);
    };

    // What this run may do: the private catalog on this machine (IzzyBlazor's own builds) and a run with no
    // account service stand for the access they were given; otherwise it's the login's.
    ItemTier Plan => proRoot is not null || account is null ? access : account.Plan;

    // Whether this run has Pro. A login that doesn't say so is renewed once first: the account may have
    // reserved the founding price, or bought Pro, since its key was signed.
    bool HasPro => Plan == ItemTier.Pro || (proRoot is null && account?.Upgrade(error) == true);

    // Said once by a command that is Pro's, when Pro is here as a preview.
    void PreviewNote()
    {
        if (proRoot is null && account is { Preview: true }) error.WriteLine(AccountSession.PreviewNote);
    }

    // izzy inspect Components/Pages/Home.razor:12:8 --json: the component there, as data for an inspector.
    int Inspect(Args args)
    {
        const string usage = "izzy inspect <file>:<line>:<col> [--stdin] --json";
        Words(args, 2, usage);
        var stdin = args.Switch("stdin");
        var folder = _projectFolder = args.Take("project");
        if (!args.Switch("json")) throw new UsageException($"izzy inspect answers as data. Usage: {usage}");
        NoSettings(args);
        if (Plan == ItemTier.Free)
        {
            error.WriteLine("Inspecting a component comes with a free IzzyBlazor account. Run izzy login.");
            return 4;
        }
        var (page, path, tag) = TagAt(args.Words[1], folder, stdin, usage);
        var inspected = TagEdit.Inspect(page, path, tag, Library);
        inspected["choices"] = Choices(Library.Find(tag.Name), ProjectInfo.FromProject(FindProject(folder)));
        Print(inspected);
        return 0;
    }

    // The values an option of a token type (Accent, Color) can take, by type, for the types the component's options
    // have: the library's, then the app's own (its extension members), so a form lists both.
    JsonObject Choices(JsonObject component, ProjectInfo project)
    {
        var library = Library.TokenTypes.Count > 0 ? Library : Components.Load(Path.Combine(AppContext.BaseDirectory, "components.json"));
        var choices = new JsonObject();
        var used = Library.Parameters(component).Select(p => Regex.Replace((string)p["type"]!, @"^Responsive<(.+)>$", "$1").TrimEnd('?')).ToHashSet(StringComparer.Ordinal);
        foreach (var (type, values) in library.TokenTypes.Where(t => used.Contains(t.Key)))
        {
            var list = new JsonArray();
            foreach (var (name, summary) in values)
                list.Add(new JsonObject { ["name"] = name, ["write"] = $"{type}.{name}", ["summary"] = summary, ["own"] = false, ["token"] = null, ["path"] = null, ["line"] = null });
            foreach (var (member, token, file, line, summary) in AppTokens.Own(project, type).Where(o => !values.Any(v => v.Name == o.Member)))
                list.Add(new JsonObject { ["name"] = member, ["write"] = $"{type}.{member}", ["summary"] = summary, ["own"] = true, ["token"] = token, ["path"] = file, ["line"] = line });
            choices[type] = list;
        }
        return choices;
    }

    // izzy theme vars --brand #0f766e: the tags IzzyTheme writes into <head> for these settings, from the app's
    // own IzzyBlazor (the package it restored) or this izzy's copy, for a preview with no app running.
    int Theme(Args args)
    {
        const string usage = "izzy theme vars [--preset <preset>] [--brand <color>] [--gray <color>] [--radius <radius>] [--density <density>] [--chart-palette <palette>] [--scrollbars <scrollbars>] [--color-scheme auto|light|dark] [--theme-color <color>|none] [--body-font <fonts>] [--heading-font <fonts>] [--mono-font <fonts>] [--heading-weight <weight>] [--project <path>] [--json]\n       izzy theme sample [the same settings] [--base <url>] [--project <path>] [--json]";
        if (args.Words.Count != 2 || args.Words[1] is not ("vars" or "sample")) throw new UsageException($"Usage: {usage}");
        var sample = args.Words[1] == "sample";
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        var baseHref = sample ? args.Take("base") : null;
        var theme = LoadTheme(sample);
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (option, parameter) in theme.Options)
            if (args.Take(option) is { } value) parameters[parameter.Name] = theme.Value(option, parameter, value);
        if (args.Options.Count > 0)
            throw new UsageException($"IzzyTheme in IzzyBlazor {theme.Version} has no --{args.Options[0].Name}. It takes: {string.Join(", ", theme.Options.Select(o => "--" + o.Option))}.");

        if (sample) return ThemeSample(theme, parameters, baseHref, json);

        var (meta, css) = theme.Render(parameters);
        var head = new StringBuilder();
        foreach (var (name, content) in meta) head.Append($"<meta name=\"{name}\" content=\"{WebUtility.HtmlEncode(content)}\" />\n");
        if (css is not null) head.Append($"<style data-ib-theme-style>{css}</style>\n");
        if (!json)
        {
            _data.Write(head.ToString());
            if (head.Length == 0) error.WriteLine("These are the library's defaults: there is nothing to write.");
            return 0;
        }
        Print(new JsonObject
        {
            // The library the tags are worked out by: the app's package, or this izzy's copy.
            ["version"] = theme.Version,
            ["source"] = theme.Source,
            ["meta"] = new JsonArray(meta.Select(m => (JsonNode)new JsonObject { ["name"] = m.Name, ["content"] = m.Content }).ToArray()),
            ["css"] = css,
            ["head"] = head.ToString(),
        });
        return 0;
    }

    // izzy theme sample: the page, from the library's own ThemeSample, with its stylesheets linked from the
    // library's folder (or --base). The JSON names the folder, so a preview can serve it at an address of its own.
    int ThemeSample(LibraryTheme theme, Dictionary<string, object?> parameters, string? baseHref, bool json)
    {
        if (theme.Assets is null && baseHref is null)
            throw new UsageException($"IzzyBlazor {theme.Version} here has no stylesheets beside it to link the sample to. Pass --base with the address izzyblazor.css is served from.");
        var page = theme.Sample(parameters, baseHref ?? new Uri(Path.TrimEndingDirectorySeparator(theme.Assets!) + Path.DirectorySeparatorChar).AbsoluteUri);
        if (!json)
        {
            _data.Write(page);
            return 0;
        }
        Print(new JsonObject
        {
            ["version"] = theme.Version,
            ["source"] = theme.Source,
            // The folder izzyblazor.css, the other stylesheets and the fonts are in, which the page links them from.
            ["assets"] = theme.Assets,
            ["html"] = page,
        });
        return 0;
    }

    // The app's own IzzyTheme where its IzzyBlazor.Core package is restored and loads on this runtime; else this
    // izzy's copy, with a line saying so when the app is on another version. With sample, an older package
    // without the theme sample gives way to this izzy's copy too.
    LibraryTheme LoadTheme(bool sample = false, bool quiet = false)
    {
        if (PackageFolder() is { } package && LibraryTheme.LibFolder(package) is { } lib
            && LibraryTheme.Load(lib, "package", Path.Combine(package, "staticwebassets")) is { } packaged)
        {
            if (!sample || packaged.HasSample) return packaged;
            error.WriteLine($"IzzyBlazor {packaged.Version} has no theme sample: using this izzy's.");
        }
        var own = LibraryTheme.Load(Path.Combine(AppContext.BaseDirectory, "library"), "tool", Path.Combine(AppContext.BaseDirectory, "library", "wwwroot"))
            ?? throw new UsageException("This izzy has no copy of the library (library/IzzyBlazor.Core.dll is missing beside it), and no app's IzzyBlazor package is restored here. Restore the app, or reinstall the tool.");
        if (!quiet && ProjectVersion(_projectFolder) is { } app && app != own.Version)
            error.WriteLine($"Using this izzy's IzzyBlazor ({own.Version}); the app is on {app}. Restore the app to use its own.");
        return own;
    }

    // izzy app set --name "Izzy CRM" --icon logo.svg: what the app is, written wherever each setting belongs.
    int SetApp(Args args)
    {
        const string usage = "izzy app set --<setting> <value> ... (izzy app lists them)";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        var project = AppProject();
        AppSettings.Image Image(string given, string option)
        {
            // A path from the app's folder first, as izzy app gives the icons it has (x-relative), else from here.
            var full = Path.GetFullPath(given, project.Directory!);
            if (!File.Exists(full)) full = Path.GetFullPath(given, workingDirectory);
            if (!File.Exists(full)) throw new UsageException($"--{option}: no file at {given}.");
            return new AppSettings.Image(given, full, File.ReadAllBytes(full));
        }
        // --icon "" alone takes every icon out.
        List<AppSettings.Image>? icons = null;
        var noIcons = false;
        while (args.Options.FindIndex(o => o.Name == "icon") >= 0)
        {
            var icon = args.Take("icon")!;
            icons ??= [];
            if (icon.Trim().Length == 0) noIcons = true;
            else icons.Add(Image(icon, "icon"));
        }
        if (noIcons && icons!.Count > 0) throw new UsageException("--icon \"\" takes every icon out: give it alone, or give only the icons to keep.");
        AppSettings.Image? social = null, brand = null, brandDark = null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        // --titles app: an action on the pages, not a value the app keeps.
        if (args.Take("titles") is { } titles) values["Titles"] = titles.Trim();
        foreach (var (option, value) in args.Options)
        {
            var setting = AppSettings.All.FirstOrDefault(s => s.Option == option || s.Name.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException($"The app has no setting --{option}. Settings: {string.Join(", ", AppSettings.All.Select(s => "--" + s.Option))}, --titles app.");
            var given = value ?? (setting.Name is "NameInTitle" or "BrandHideName" ? "true" : throw new UsageException($"--{setting.Option} needs a value."));
            if (setting.Name == "SocialImage" && given.Length > 0) social = Image(given, setting.Option);
            if (setting.Name == "BrandImage" && given.Trim().Length > 0) brand = Image(given, setting.Option);
            if (setting.Name == "BrandImageDark" && given.Trim().Length > 0) brandDark = Image(given, setting.Option);
            values[setting.Name] = given.Trim();
        }
        if (values.Count == 0 && icons is null) throw new UsageException($"Nothing to set. Usage: {usage}");
        Check(values, "Language", @"^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{1,8})*$", "--language is a BCP 47 tag, such as en, en-US or pt-BR");
        Check(values, "License", @"^\(?[A-Za-z0-9.+-]+\)?(?: (?:AND|OR|WITH) \(?[A-Za-z0-9.+-]+\)?)*$", "--license is an SPDX id, such as MIT or Apache-2.0");
        Check(values, "Version", @"^\d+(?:\.\d+){0,3}(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$", "--version is a version, such as 1.2.0 or 2.0.0-beta.1");
        if (values.TryGetValue("Repository", out var repository) && repository.Length > 0 && !(Uri.TryCreate(repository, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" or "git" or "ssh"))
            throw new UsageException($"--repository is the repository's address, such as https://github.com/acme/crm, not \"{repository}\".");
        HashSet<string>? names = null;
        if (values.GetValueOrDefault("BrandIcon") is { Length: > 0 })
            try { names = [.. LoadTheme().Icons.Sets.SelectMany(s => s.Icons).Select(i => i.Write)]; }
            catch (UsageException) { }
        var changes = AppSettings.Set(project, Library, values, icons, social, names, brand, brandDark);
        var exit = Edited(changes, project, flags, stdin: false);
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && !flags.Json)
        {
            // A setting with nowhere to go (--brand-icon with no AppBrand) isn't one the app has: the warning said why.
            var now = AppSettings.Read(project).Values;
            // An image is given as a file and kept as its copy: it's one the app has when it has any.
            var missed = values.Any(v => now.TryGetValue(v.Key, out var has) && has is JsonValue value && value.TryGetValue<string>(out var text)
                && (v.Key is "SocialImage" or "BrandImage" or "BrandImageDark" ? (text.Length == 0) != (v.Value.Length == 0) : text != v.Value));
            output.WriteLine(missed ? "Nothing was changed." : "Nothing to change: the app has these settings.");
        }
        return exit;

        static void Check(Dictionary<string, string> values, string name, string pattern, string message)
        {
            if (values.TryGetValue(name, out var value) && value.Length > 0 && !Regex.IsMatch(value, pattern)) throw new UsageException($"{message}, not \"{value}\".");
        }
    }

    // izzy app: what the app is now, and app set's settings as JSON Schema with its values as defaults.
    int DescribeApp(Args args)
    {
        Words(args, 2, "izzy app [--project <path>] [--json]");
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var state = AppSettings.Read(project);
        var schema = AppSettings.Schema(state);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject
                {
                    ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host, ["client"] = project.Client,
                },
                ["settings"] = schema,
                ["icons"] = new JsonArray(state.Icons.Select(i => (JsonNode)i).ToArray()),
                ["warnings"] = new JsonArray(state.Warnings.Select(w => (JsonNode)w).ToArray()),
                ["warningsDetail"] = WarningDetails.Of(state.Warnings),
            });
            return 0;
        }
        output.WriteLine($"{project.Name} ({Path.Combine(project.Host, project.Name + ".csproj")})");
        var width = AppSettings.All.Max(s => s.Title.Length) + 2;
        foreach (var s in AppSettings.All)
        {
            var value = s.Name == "Icons" ? string.Join(", ", state.Icons.Select(i => $"{(string?)i["path"] ?? (string)i["href"]!} ({(string)i["rel"]!}, {i["sizes"]})")) : state.Values.GetValueOrDefault(s.Name) switch
            {
                null => "",
                JsonArray a => string.Join(", ", a.Select(n => (string?)n)),
                var v when v.GetValueKind() is JsonValueKind.True or JsonValueKind.False => (bool)v ? "yes" : "no",
                var v => (string?)v ?? "",
            };
            output.WriteLine($"  {s.Title.PadRight(width)}{(value.Length == 0 ? "(none)" : value)}");
        }
        output.WriteLine();
        output.WriteLine("izzy app set --<setting> <value> changes them, such as izzy app set --name \"Izzy CRM\".");
        foreach (var warning in state.Warnings) error.WriteLine($"{(WarningDetails.Suggests(warning) ? "suggestion" : "warning")}: {warning}");
        return 0;
    }

    // izzy set Components/Pages/Home.razor:12:8 --variant Outline --unset size: the edit, as a changeset.
    int Set(Args args)
    {
        if (args.Words.Count > 1 && args.Words[1].ToLowerInvariant() is "app" or "database" or "email" or "user")
            throw MovedToGroup("set", args.Words[1]);
        if (args.Words.Count is 2 or 3 && args.Words[1].Equals("page", StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"izzy set page <file> is izzy set <file> now: izzy set {args.Words.ElementAtOrDefault(2) ?? "<file>"} --access <who>.");
        // izzy set Components/Pages/Orders.razor --access Admin: a file with no position is the page itself.
        // The same for its address: izzy set Components/Pages/Orders.razor --route sales/orders.
        if (args.Words.Count == 2 && args.Has("route") && !System.Text.RegularExpressions.Regex.IsMatch(args.Words[1], @":\d+(:\d+)?$"))
            return args.Has("access") ? throw new UsageException("Change the address and the access one at a time: --route, then --access.") : SetRoute(args);
        if (args.Words.Count == 2 && args.Has("access") && !System.Text.RegularExpressions.Regex.IsMatch(args.Words[1], @":\d+(:\d+)?$"))
        {
            args.Words.Insert(1, "page");
            return SetPage(args);
        }
        const string usage = "izzy set <file>:<line>:<col> --<option> <value> ... [--unset <option>]";
        Words(args, 2, usage);
        var stdin = args.Switch("stdin");
        var folder = _projectFolder = args.Take("project");
        var flags = Flags(args);
        var changes = new List<(string, string?)>();
        while (args.Take("unset") is { } removed) changes.Add((removed, null));
        // What's left are the component's options. One with no value is a switch turned on.
        changes.AddRange(args.Options.Select(o => (o.Name, (string?)(o.Value ?? TagEdit.Switch))));
        if (changes.Count == 0) throw new UsageException($"Nothing to set. Usage: {usage}");
        if (stdin && !flags.Json) throw new UsageException("--stdin answers with the changes as data: add --json.");
        if (Plan == ItemTier.Free)
        {
            error.WriteLine("Changing a component's options with izzy set comes with a free IzzyBlazor account. Run izzy login.");
            return 4;
        }
        var (page, path, tag) = TagAt(args.Words[1], folder, stdin, usage);
        var project = ProjectInfo.FromProject(FindProject(folder));
        var edits = TagEdit.Set(page, path, tag, Library, changes);
        var changeset = new Changeset { Creates = [], Inserts = edits, Packages = [], Conflicts = [], Warnings = [] };
        Expect(changeset);
        var write = !flags.DryRun && !stdin;
        if (flags.Diff && !stdin && !flags.Json) _data.Write(MaskedDiff(changeset, project));
        if (flags.Json) Print(ChangesetJson(changeset, write));
        if (edits.Count == 0)
        {
            if (!flags.Json) output.WriteLine("Nothing to change.");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changeset, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changeset, project.Directory!);
        if (!flags.Json) Summary(changeset, "Created", "Changed", "Added package");
        return 0;
    }

    // izzy wrap Components/Pages/Home.razor:12:5 --with Card: a wrapper around the element there, or around
    // the siblings from it to a second position (…:12:5-18:9). --suggest lists the wrappers that fit.
    int Wrap(Args args)
    {
        const string usage = "izzy wrap <file>:<line>:<col>[-<line>:<col>] --with <component> [--<option> <value> ...], or --suggest --json";
        Words(args, 2, usage);
        var stdin = args.Switch("stdin");
        var suggest = args.Switch("suggest");
        var folder = _projectFolder = args.Take("project");
        var with = suggest ? null : args.Take("with") ?? throw new UsageException($"Say what to wrap it in. Usage: {usage}");
        var flags = Flags(args);
        if ((stdin || suggest) && !flags.Json) throw new UsageException($"{(suggest ? "--suggest" : "--stdin")} answers as data: add --json.");
        if (suggest) NoSettings(args);
        if (Plan == ItemTier.Free)
        {
            error.WriteLine("Wrapping markup with izzy wrap comes with a free IzzyBlazor account. Run izzy login.");
            return 4;
        }
        var (page, path, start, end, project) = RangeAt(args.Words[1], folder, stdin, usage);
        var (from, to, run, parent) = Restructure.Range(page, path, start, end);
        if (suggest)
        {
            Print(new JsonObject { ["path"] = path, ["start"] = from, ["end"] = to, ["suggestions"] = Restructure.Suggest(run, parent, Library) });
            return 0;
        }
        var options = args.Options.Select(o => (o.Name, (string?)(o.Value ?? TagEdit.Switch))).ToList();
        var name = Restructure.WrapperName(with!, Library);
        var edits = Restructure.Wrap(page, path, from, to, name, Restructure.OpenTag(name, Library, options), Imports(project, path), Library);
        return Edited(new Changeset { Creates = [], Inserts = edits, Packages = [], Conflicts = [], Warnings = [] }, project, flags, stdin);
    }

    // izzy unwrap Components/Pages/Home.razor:12:5: the element there goes, and what it holds moves out a level.
    int Unwrap(Args args)
    {
        const string usage = "izzy unwrap <file>:<line>:<col>";
        Words(args, 2, usage);
        var stdin = args.Switch("stdin");
        var folder = _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        if (stdin && !flags.Json) throw new UsageException("--stdin answers with the changes as data: add --json.");
        if (Plan == ItemTier.Free)
        {
            error.WriteLine("Unwrapping markup with izzy unwrap comes with a free IzzyBlazor account. Run izzy login.");
            return 4;
        }
        var (page, path, start, end, project) = RangeAt(args.Words[1], folder, stdin, usage);
        if (end is not null) throw new UsageException($"izzy unwrap takes one position. Usage: {usage}");
        var element = Restructure.At(page, Restructure.Elements(page), start) ?? throw new UsageException($"No element at that place in {path}: put the position on a tag.");
        var edits = Restructure.Unwrap(page, path, element, Library);
        return Edited(new Changeset { Creates = [], Inserts = edits, Packages = [], Conflicts = [], Warnings = [] }, project, flags, stdin);
    }

    // izzy extract Components/Pages/Home.razor:12:5-30:9 --name OrderSummary: the markup there becomes a component
    // of its own, in the page's folder or the one --folder names, and its tag takes the markup's place.
    int Extract(Args args)
    {
        const string usage = "izzy extract <file>:<line>:<col>[-<line>:<col>] --name <Name> [--folder <folder>]";
        Words(args, 2, usage);
        var stdin = args.Switch("stdin");
        var folder = _projectFolder = args.Take("project");
        var name = args.Take("name") ?? throw new UsageException($"Give the new component a name. Usage: {usage}");
        var into = args.Take("folder");
        var flags = Flags(args);
        NoSettings(args);
        if (stdin && !flags.Json) throw new UsageException("--stdin answers with the changes as data: add --json.");
        if (!Regex.IsMatch(name, "^[A-Z][A-Za-z0-9_]*$"))
            throw new UsageException($"--name is a component's name, such as OrderSummary, not \"{name}\": it starts with a capital letter and has no spaces.");
        if (Library.Options(name) is not null) throw new UsageException($"{name} is an IzzyBlazor component's name. Choose another --name.");
        if (Plan == ItemTier.Free)
        {
            error.WriteLine("Moving markup to a component with izzy extract comes with a free IzzyBlazor account. Run izzy login.");
            return 4;
        }
        var (page, path, start, end, project) = RangeAt(args.Words[1], folder, stdin, usage);
        var (from, to, _, _) = Restructure.Range(page, path, start, end);
        var own = Path.GetDirectoryName(path)!.Replace('\\', '/');
        var target = own;
        if (into is not null)
        {
            target = into.Replace('\\', '/').Trim('/');
            if (target.Split('/').Any(part => part is "" or "." or "..") || Path.IsPathRooted(target))
                throw new UsageException($"--folder is a folder in the project, such as Components/Shared, not \"{into}\".");
            // From the project's folder, as izzy add razor takes it; and in the project the page is in, which is the one that can see it.
            bool InClient(string f) => project.Client is { } client && f.StartsWith(client, StringComparison.Ordinal);
            if (InClient(path) && !InClient(target) && !(project.Host.Length > 0 && target.StartsWith(project.Host, StringComparison.Ordinal))) target = project.Client + target;
            else target = Pages.InApp(project, target + "/").TrimEnd('/');
            if (InClient(path) != InClient(target))
                throw new UsageException($"--folder is a folder of the project the page is in, under {(InClient(path) ? project.Client! : project.Host).TrimEnd('/')}.");
        }
        var file = (target.Length > 0 ? target + "/" : "") + name + ".razor";
        if (project.ReadFile(file) is not null) throw new UsageException($"{file} is already there. Choose another --name or --folder.");
        var elsewhere = !target.Equals(own, StringComparison.OrdinalIgnoreCase);
        var (edits, create, warnings) = Restructure.Extract(page, path, from, to, name, file, Library, project.ReadFile(path + ".cs"), elsewhere ? Pages.NamespaceOf(project, path) : null);
        // A component in another folder is in another namespace: the page names it, unless an _Imports.razor does.
        if (elsewhere && Restructure.Using(page, path, Imports(project, path), Pages.NamespaceOf(project, file), Inserts.Hash(page)) is { } added) edits.Insert(0, added);
        return Edited(new Changeset { Creates = [create], Inserts = edits, Packages = [], Conflicts = [], Warnings = warnings }, project, flags, stdin);
    }

    // izzy doctor: whether what izzy needs is in place on this machine and in this app, each check with what it
    // found and how to put it right. It changes nothing; --build also builds the app.
    int Doctor(Args args)
    {
        const string usage = "izzy doctor [--build] [--browser <path>] [--project <path>] [--json]";
        Words(args, 1, usage);
        var folder = _projectFolder = args.Take("project");
        var json = args.Switch("json");
        var build = args.Switch("build");
        var browser = args.Take("browser");
        NoSettings(args);
        var checks = new JsonArray();
        // fix says what to do, in a sentence; command is the one command that does it, when there is one, and
        // url the page to get it from, so an editor can offer a button for either.
        void Check(string id, string title, string level, string found, string? detail = null, string? fix = null, string? command = null, string? url = null) =>
            checks.Add(new JsonObject { ["id"] = id, ["title"] = title, ["level"] = level, ["found"] = found, ["detail"] = detail, ["fix"] = fix, ["command"] = command, ["url"] = url });
        const string download = "https://dotnet.microsoft.com/download";
        var izzy = Generator.IzzyBlazorVersion;

        // The app, when this is one.
        ProjectInfo? project = null;
        string? none = null;
        try { project = ProjectInfo.FromProject(FindProject(folder)); }
        catch (Exception e) when (e is UsageException or GenerationException or System.Xml.XmlException) { none = e.Message; }
        var directory = project?.Directory ?? (folder is not null && Directory.Exists(Path.GetFullPath(folder, workingDirectory)) ? Path.GetFullPath(folder, workingDirectory) : workingDirectory);

        // The SDK dotnet picks in that folder: a global.json there can name another.
        string? sdk = null;
        try
        {
            using var process = DotnetHost.Start(directory, ["--version"], "so the SDK wasn't checked.");
            sdk = process.StandardOutput.ReadToEnd().Trim().Split('\n')[^1].Trim();
            process.WaitForExit();
            if (process.ExitCode != 0) sdk = null;
        }
        catch (GenerationException) { }
        if (sdk is null || !int.TryParse(sdk.Split('.')[0], out var major))
            Check("sdk", ".NET SDK", "fail", "Not found", "IzzyBlazor needs the .NET 10 SDK or later. A global.json in this folder may name one that isn't installed.", "Install the .NET 10 SDK or later.", url: download);
        else if (major < 10)
            Check("sdk", ".NET SDK", "fail", sdk, "IzzyBlazor needs the .NET 10 SDK or later. A global.json in this folder may hold it at an older one.", "Install the .NET 10 SDK or later.", url: download);
        else Check("sdk", ".NET SDK", "ok", sdk);

        Check("izzy", "izzy", "ok", izzy);

        if (project is null && folder is not null && !Directory.Exists(Path.GetFullPath(folder, workingDirectory)) && !File.Exists(Path.GetFullPath(folder, workingDirectory)))
            Check("app", "IzzyBlazor app", "fail", "Nothing at " + folder, none, "Give --project the app's folder or its project file.");
        else if (project is null)
            Check("app", "IzzyBlazor app", "info", "None in this folder", none, "Create an app with izzy new starter blazor -n <name>, or open a Blazor app's folder and run izzy init.");
        else
        {
            var package = ProjectVersion(folder);
            if (package is null)
            {
                var csproj = File.ReadAllText(Path.Combine(project.Directory!, project.Host, project.Name + ".csproj"));
                if (ReferencesIzzyBlazor(csproj)) Check("app", "IzzyBlazor app", "ok", $"{project.Name}: IzzyBlazor, version set outside the project file");
                else Check("app", "IzzyBlazor app", "info", $"{project.Name} doesn't reference IzzyBlazor", "izzy can set it up: the package, the stylesheet, the theme and the services.", "Set up IzzyBlazor in this app.", "izzy init");
            }
            else if (package == izzy) Check("app", "IzzyBlazor app", "ok", $"{project.Name}: IzzyBlazor {package}");
            else
                Check("app", "IzzyBlazor app", "warn", $"{project.Name}: IzzyBlazor {package}", $"izzy is {izzy} and the app uses {package}. What izzy adds is written for its own version, so keep the two the same.",
                    "Move the app to this izzy's version.", $"izzy upgrade --apply --to {izzy}");

            if (ToolManifest.Pinned(directory) is not { } pinned)
                Check("tool", "The app's own izzy", "info", "Not in a tool manifest", "The izzy on this machine is used. An app that lists izzy in .config/dotnet-tools.json gives everyone who works on it the same version.", $"Add it in the app's folder: dotnet new tool-manifest, then dotnet tool install IzzyBlazor.Cli --version {package ?? izzy}.");
            else if (package is not null && pinned.Version != package)
                Check("tool", "The app's own izzy", "warn", $"{pinned.Version} in {Path.GetRelativePath(directory, pinned.File).Replace('\\', '/')}", $"The app's package is {package}: its izzy should be the same version.", "Move the app's package and its izzy to one version.", "izzy upgrade --apply");
            else Check("tool", "The app's own izzy", "ok", $"{pinned.Version} in {Path.GetRelativePath(directory, pinned.File).Replace('\\', '/')}");

            if (build)
            {
                string text;
                int exit;
                try
                {
                    using var process = DotnetHost.Start(project.Directory!, ["build", Path.Combine(project.Host, project.Name + ".csproj"), "--nologo", "-v", "q"], "so the app wasn't built.");
                    text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    exit = process.ExitCode;
                }
                catch (GenerationException e) { (text, exit) = (e.Message, 1); }
                var errors = text.Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"\berror\b")).Distinct().ToList();
                if (exit == 0) Check("build", "Build", "ok", "The app builds");
                else Check("build", "Build", "fail", errors.Count > 0 ? $"{errors.Count} error{(errors.Count == 1 ? "" : "s")}" : "The build failed", errors.FirstOrDefault() ?? text.Trim(), "Fix the errors, then build again.", "dotnet build");
            }
        }

        if (account is null) Check("account", "Account", "info", "This izzy has no account service");
        else if (!account.SignedIn) Check("account", "Account", "info", "Not logged in", "Everything open works without an account. A free account adds app starters, page layouts, blocks, the CRM kit and the audit's verdicts.", "Log in with a free account.", "izzy login");
        else Check("account", "Account", "ok", account.Preview ? "Logged in: Pro preview" : account.Plan == ItemTier.Pro ? "Logged in: Pro" : "Logged in: Free");
        // The account's copy of the templates: with files missing, a command would work from half of it.
        if (account is { SignedIn: true })
            switch (account.CatalogWhole)
            {
                case true: Check("templates", "Account templates", "ok", $"On this machine, for izzy {izzy}"); break;
                case false:
                    Check("templates", "Account templates", "warn", $"Damaged: files are missing for izzy {izzy}", "izzy doesn't use a damaged copy. It downloads the templates again the next time it adds or makes something.",
                        "Connect to the internet and run the command you need.");
                    break;
                default: Check("templates", "Account templates", "info", $"Not on this machine yet, for izzy {izzy}", "izzy downloads them the first time it adds or makes something."); break;
            }

        string? chrome = null;
        string? wrong = null;
        try { chrome = Chromium.Find(browser); }
        catch (UsageException e) { wrong = e.Message; }
        if (chrome is not null) Check("browser", "Browser for the audit", "ok", chrome);
        else Check("browser", "Browser for the audit", "warn", wrong ?? "Chrome, Edge or Chromium not found", "izzy audit opens pages in one of them. Everything else works without.", "Install Chrome or Edge, or name a browser with izzy audit --browser <path> or IZZY_BROWSER.", url: "https://www.google.com/chrome/");

        var failed = checks.Count(c => (string)c!["level"]! == "fail");
        if (json)
        {
            Print(new JsonObject { ["ok"] = failed == 0, ["izzy"] = izzy, ["checks"] = checks });
            return 0;
        }
        foreach (var check in checks)
        {
            var level = (string)check!["level"]!;
            output.WriteLine($"{level switch { "ok" => "ok  ", "warn" => "warn", "fail" => "FAIL", _ => "info" }}  {(string)check["title"]!}: {(string)check["found"]!}");
            if (level != "ok" && (string?)check["detail"] is { } detail) output.WriteLine($"      {detail}");
            if (level != "ok" && (string?)check["fix"] is { } fix) output.WriteLine($"      Fix: {fix}");
            if (level != "ok" && (string?)check["command"] is { } command) output.WriteLine($"      Run: {command}");
            if (level != "ok" && (string?)check["url"] is { } url) output.WriteLine($"      See: {url}");
        }
        return failed == 0 ? 0 : 1;
    }

    // A changeset printed, shown or written, as izzy set does: an editor's buffer (--stdin) is never written.
    // extra: more for the JSON answer, after the changeset's own (izzy set --route's unsure and under).
    int Edited(Changeset changeset, ProjectInfo project, (bool Json, bool DryRun, bool Diff, bool Overwrite) flags, bool stdin, JsonObject? extra = null)
    {
        Expect(changeset);
        var write = !flags.DryRun && !stdin;
        if (flags.Diff && !stdin && !flags.Json) _data.Write(MaskedDiff(changeset, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changeset, write);
            foreach (var (key, value) in extra ?? []) json[key] = value?.DeepClone();
            Print(json);
        }
        foreach (var warning in changeset.Warnings) error.WriteLine($"warning: {warning}");
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changeset, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changeset, project.Directory!);
        if (!flags.Json) Summary(changeset, "Created", "Changed", "Added package");
        return 0;
    }

    // The page and the offsets of <file>:<line>:<col>, or of a range of two: <file>:<line>:<col>-<line>:<col>.
    (string Page, string Path, int Start, int? End, ProjectInfo Project) RangeAt(string at, string? folder, bool stdin, string usage)
    {
        var project = ProjectInfo.FromProject(FindProject(folder));
        var range = Regex.Match(at, @"^(?<first>.+:\d+:\d+)-(?:.+:)?(?<line>\d+):(?<col>\d+)$");
        var (path, line, column) = Position(range.Success ? range.Groups["first"].Value : at, project);
        RazorFile(path);
        if (column is not { } col) throw new UsageException($"Give the column too. Usage: {usage}");
        var page = stdin ? ReadStdin() : project.ReadFile(path) ?? throw new UsageException($"{path} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
        int? end = range.Success ? RazorPage.Offset(page, path, int.Parse(range.Groups["line"].Value), int.Parse(range.Groups["col"].Value)) : null;
        return (page, path, RazorPage.Offset(page, path, line, col), end, project);
    }

    // The text of the _Imports.razor files that apply to a file.
    static string Imports(ProjectInfo project, string path)
    {
        var imports = new StringBuilder();
        for (var directory = Path.GetDirectoryName(path); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            imports.Append(project.ReadFile((directory.Length > 0 ? directory.Replace('\\', '/') + "/" : "") + "_Imports.razor")).Append('\n');
            if (directory.Length == 0) break;
        }
        return imports.ToString();
    }

    // The page (from standard input for an editor's buffer) and the component's tag at <file>:<line>:<col>.
    (string Page, string Path, RazorTag Tag) TagAt(string at, string? folder, bool stdin, string usage)
    {
        var project = ProjectInfo.FromProject(FindProject(folder));
        var (path, line, column) = Position(at, project);
        RazorFile(path);
        if (column is not { } col) throw new UsageException($"Give the column too. Usage: {usage}");
        var page = stdin ? ReadStdin() : project.ReadFile(path) ?? throw new UsageException($"{path} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
        var tag = TagEdit.Find(page, RazorPage.Offset(page, path, line, col), Library)
            ?? throw new UsageException($"No IzzyBlazor component at {path}:{line}:{col}.");
        return (page, path, tag);
    }

    static void RazorFile(string path)
    {
        if (!path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)) throw new UsageException($"{path} isn't a .razor file: components go on a page or in a component.");
    }

    // A folder's name as Razor writes it in a namespace: my-area is my_area, 2024 is _2024.
    internal static string NamespacePart(string folder)
    {
        var part = new string(folder.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
        return part.Length > 0 && char.IsDigit(part[0]) ? "_" + part : part;
    }

    // <file>:<line> or <file>:<line>:<col>, the file relative to here (or absolute), inside the project.
    (string Path, int Line, int? Column) Position(string at, ProjectInfo project)
    {
        var parts = at.Split(':');
        int? column = null;
        var count = parts.Length;
        // The last one or two parts are numbers; what's before them is the file (C:\app\Home.razor has a colon too).
        if (count >= 3 && int.TryParse(parts[^1], out var second) && int.TryParse(parts[^2], out var first) && first >= 1 && second >= 1)
        {
            column = second;
            count -= 2;
            return Named(first);
        }
        if (count >= 2 && int.TryParse(parts[^1], out var line) && line >= 1)
        {
            count -= 1;
            return Named(line);
        }
        throw new UsageException($"--at is <file>:<line> or <file>:<line>:<col>, such as Components/Pages/Home.razor:12, not \"{at}\".");

        (string, int, int?) Named(int line)
        {
            return (InProject(string.Join(':', parts[..count]), project), line, column);
        }
    }

    // The IzzyBlazor version the app in this folder references, for a front end to compare with the data's.
    string? ProjectVersion(string? folder)
    {
        try
        {
            var project = ProjectInfo.FromProject(FindProject(folder));
            var csproj = File.ReadAllText(Path.Combine(project.Directory!, project.Host, project.Name + ".csproj"));
            return Regex.Match(csproj, """<PackageReference\s[^>]*?Include="IzzyBlazor(?:\.Core)?"[^>]*>""", RegexOptions.IgnoreCase) is { Success: true } reference
                && Regex.Match(reference.Value, """Version="([^"]+)" """.TrimEnd(), RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;
        }
        catch (Exception e) when (e is UsageException or GenerationException or IOException)
        {
            return null;
        }
    }

    Components? _library;

    // The app's own version of the components where its IzzyBlazor.Core package holds the data (alpha.26 on);
    // else this tool's, with a line saying so when the app is on another version.
    Components Library => _library ??= LoadLibrary();

    // The --project a command was given, for finding the app's package.
    string? _projectFolder;

    Components LoadLibrary()
    {
        if (PackageFolder() is { } package && Path.Combine(package, "tools", "izzy", "components.json") is var path && File.Exists(path)
            && Components.FromPackage(path) is { } packaged) return packaged;
        var own = Components.Load(Path.Combine(AppContext.BaseDirectory, "components.json"));
        if (ProjectVersion(_projectFolder) is { } app && app != own.Version)
            error.WriteLine($"Using this izzy's component data ({own.Version}); the app is on {app}.");
        return own;
    }

    // The IzzyBlazor.Core package the app restored (its folder in the package cache), from its obj/project.assets.json.
    string? PackageFolder()
    {
        try
        {
            var project = ProjectInfo.FromProject(FindProject(_projectFolder));
            var assets = Path.Combine(project.Directory!, project.Host, "obj", "project.assets.json");
            if (!File.Exists(assets) || JsonNode.Parse(File.ReadAllText(assets)) is not JsonObject restored) return null;
            var library = restored["libraries"]?.AsObject().FirstOrDefault(l => l.Key.StartsWith("IzzyBlazor.Core/", StringComparison.OrdinalIgnoreCase)).Value;
            if ((string?)library?["type"] != "package" || (string?)library["path"] is not { } relative) return null;
            return (restored["packageFolders"]?.AsObject() ?? []).Select(f => Path.Combine(f.Key, relative)).FirstOrDefault(Directory.Exists);
        }
        catch (Exception e) when (e is UsageException or GenerationException or IOException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    int New(Args args)
    {
        // izzy new starter sidebar, izzy new kit crm: the kind, then the id.
        const string usage = "izzy new starter|kit <id> [-n <name>]";
        if (args.Words.Count == 2 && Catalog.Items.TryGetValue(args.Words[1], out var named) && named.Manifest.Kind.MakesProject())
            throw new UsageException($"Say what {named.Manifest.Id} is: {named.Manifest.NewCommand()} -n <name>.");
        Words(args, 3, usage);
        if (args.Words[1] is not ("starter" or "kit")) throw new UsageException($"Usage: {usage}");
        var item = Named(args.Words[1], args.Words[2], "izzy new", usage);
        if (!item.Manifest.Kind.MakesProject())
            throw new UsageException($"{item.Manifest.Id} goes into a project you have: {item.Manifest.AddCommand()}.");
        if (!item.Manifest.Kind.ToString().Equals(args.Words[1], StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{item.Manifest.Id} is a {item.Manifest.Kind.ToString().ToLowerInvariant()}: {item.Manifest.NewCommand()} -n <name>.");
        var name = args.Take("name");
        if (name is not null && (name.IndexOfAny(['/', '\\']) >= 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new UsageException($"\"{name}\" isn't a project name. Give the folder with -o.");
        var folder = args.Take("output");
        var directory = Path.GetFullPath(folder ?? name ?? ".", workingDirectory);
        name ??= Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        // A folder that holds an app already: a new one would mix its files in. IzzyBlazor in that app is izzy init's.
        if (Directory.Exists(directory) && Directory.EnumerateFiles(directory)
                .FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".csproj" or ".sln" or ".slnx") is { } app)
        {
            var where = Path.GetRelativePath(workingDirectory, directory) is var shown && shown == "." ? "This folder" : shown;
            throw new UsageException($"{where} already holds an app ({Path.GetFileName(app)}), so izzy won't make one in it. For a new app: {item.Manifest.NewCommand()} -n <Name>{(where == "This folder" ? ", in the folder above" : ", with another name")}. To add IzzyBlazor to this app: izzy init{(where == "This folder" ? "" : $" --project {where}")}.");
        }
        // Inside a project's folder: that project builds every file under it, the new app's too. (A solution's folder is
        // fine: its apps sit in folders of their own.) A folder above that izzy can't read holds none it can see.
        static string? ProjectIn(string folder)
        {
            try { return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.csproj").FirstOrDefault() : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
        }
        for (var up = Path.GetDirectoryName(directory); up is not null; up = Path.GetDirectoryName(up))
            if (ProjectIn(up) is { } outer)
            {
                var beside = Path.GetRelativePath(workingDirectory, Path.Combine(Path.GetDirectoryName(up) ?? up, name));
                throw new UsageException($"{Path.GetRelativePath(workingDirectory, directory)} is inside the folder of {Path.GetRelativePath(workingDirectory, outer)}, which would build the new app's files as its own. Make it beside that project: {item.Manifest.NewCommand()} -n {name} -o {beside}");
            }
        var flags = Flags(args);
        var project = ProjectInfo.ForNewProject(name, Catalog.NamesInApps()) with { ReadFile = path => ReadFile(directory, path) };
        var (authGiven, authSecret) = NewAuthSettings(item.Manifest, args);
        var users = args.Switch("users");
        var admins = Admins(args);
        if (users && !HasPro) return UsersNeedPro();
        var given = NewDatabase(item.Manifest, args);
        var usersNotes = new List<string>();
        if (project.RootNamespace != Names.SafeNamespace(name))
            usersNotes.Add($"The app is {name}, and its code is in the {project.RootNamespace} namespace: {name} is also the name of a page or folder izzy makes, and C# would mix the two up.");
        // A kit whose steps add the Users page takes --admin for it, as add page users does.
        var kitUsers = item.Manifest.Steps.Any(t => t.Run.StartsWith("add page users", StringComparison.Ordinal));
        var stepRecords = new List<(ItemManifest Item, Changeset Record)>();
        var changes = NewUsers(NewAuth(Generator.Generate(item, given, project, merge: BlockMerge(project)), project, directory, authGiven, authSecret, out var authChange),
            project, directory, users, kitUsers ? [] : admins, usersNotes, out var usersChange);
        var afterWrite = new List<string>();
        changes = KitSteps(item, changes, project, directory, admins, usersNotes, stepRecords, afterWrite, out var kitUsersChange);
        usersChange ??= kitUsersChange;
        NoEditorFilesAlone(changes.Settings);
        // A project named as a package it references can't restore (NU1108: the project and the package make a cycle).
        var packageIds = changes.Creates.Where(c => c.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && c.Text is not null)
            .SelectMany(c => Regex.Matches(c.Text!, """<PackageReference\s+Include="([^"]+)" """.TrimEnd()).Select(m => m.Groups[1].Value))
            .Concat(changes.Packages.Select(p => p.Id));
        if (packageIds.FirstOrDefault(id => id.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } package)
            throw new UsageException($"The app can't be named {name}: it uses the {package} package, and NuGet can't restore a project named as a package it uses. Choose another name: {item.Manifest.NewCommand()} -n <Name>.");
        // --mcp: the agent files are izzy agent's to write, with izzy's own server and the skill beside the
        // docs server the starter's files name.
        var agent = changes.Settings.GetValueOrDefault("Mcp") == "true";
        if (agent)
            changes = new Changeset
            {
                Creates = [.. changes.Creates.Where(c => !c.Path.EndsWith("mcp.json", StringComparison.Ordinal))], Inserts = changes.Inserts,
                Packages = changes.Packages, Conflicts = [.. changes.Conflicts.Where(c => !c.EndsWith("mcp.json", StringComparison.Ordinal))],
                Warnings = changes.Warnings, Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
            };
        var exit = Finish(item, changes, project, directory, existing: false, flags);
        if (exit == 0 && agent) AgentFiles.Write(directory, flags.DryRun, flags.Json ? TextWriter.Null : output, error);
        if (exit == 0 && authChange is not null && !flags.DryRun)
        {
            if (authChange.Secret is not null) Auth.Secrets.Set(authChange.SecretsPath!, authChange.SecretKey!, authChange.Secret);
            if (!flags.Json) AuthNext(authChange);
        }
        if (exit == 0 && !flags.DryRun && usersChange is not null) RecordUsers(directory, usersChange);
        if (exit == 0 && !flags.DryRun) foreach (var (stepItem, record) in stepRecords) Record(directory, stepItem, record);
        if (exit == 0) KitCommands(afterWrite, directory, !flags.DryRun && changes.Restore && !_restoreFailed, flags.Json, usersNotes);
        if (exit == 0 && !flags.Json && usersNotes.Count > 0)
        {
            output.WriteLine();
            foreach (var note in usersNotes) output.WriteLine(note);
        }
        // SQL Server on this machine logs in as the Windows user; a container (on a Mac, on Linux) takes a SQL login.
        if (exit == 0 && !flags.DryRun && !flags.Json && changes.Settings.GetValueOrDefault("Database")?.Equals("SqlServer", StringComparison.OrdinalIgnoreCase) == true
            && changes.Settings.GetValueOrDefault("UseLocalDB")?.Equals("true", StringComparison.OrdinalIgnoreCase) != true)
        {
            output.WriteLine();
            output.WriteLine("The SQL Server connection is this machine's server, logged in as your Windows account. For SQL Server in a container (on a Mac, on Linux), give a SQL login and trust the container's own certificate:");
            output.WriteLine("izzy database set --auth sql --user sa --password-stdin --trust-server-certificate");
        }
        return exit == 0 && _restoreFailed ? 1 : exit;
    }

    // A new app's dotnet restore failed: what it said is above, and the command ends with exit code 1.
    bool _restoreFailed;

    ReleaseChanges? _changes;

    ReleaseChanges Changes => _changes ??= ReleaseChanges.Load(ReleaseChanges.Beside);

    // .izzy/upgrade.json: the release the app came from, for izzy upgrade. An update before izzy upgrade has
    // run keeps the older one.
    static string UpgradeRecord(string root) => Path.Combine(root, ".izzy", "upgrade.json");

    static string? RecordedFrom(string root)
    {
        try
        {
            return File.Exists(UpgradeRecord(root)) && (string?)JsonNode.Parse(File.ReadAllText(UpgradeRecord(root)))?["from"] is { } from && ToolManifest.Exact(from) ? from : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    static void RecordFrom(string root, string from)
    {
        if (RecordedFrom(root) is { } earlier && Releases.Compare(earlier, from) <= 0) return;
        Directory.CreateDirectory(Path.GetDirectoryName(UpgradeRecord(root))!);
        File.WriteAllText(UpgradeRecord(root), new JsonObject { ["from"] = from }.ToJsonString(Json) + "\n");
    }

    // The elements that reference IzzyBlazor in a project file, but for those commented out.
    static IEnumerable<Match> PackageElements(string text)
    {
        var comments = Regex.Matches(text, "<!--.*?-->", RegexOptions.Singleline);
        return Regex.Matches(text, """<(PackageReference|PackageVersion)\s[^>]*?(?:Include|Update)="(IzzyBlazor(?:\.Core)?)"[^>]*>""", RegexOptions.IgnoreCase)
            .Where(m => !comments.Any(c => m.Index > c.Index && m.Index < c.Index + c.Length));
    }

    // The oldest IzzyBlazor version the app's project files name.
    internal static string? AppVersion(AppLayout layout) =>
        layout.VersionFiles
            .SelectMany(path => PackageElements(File.ReadAllText(Path.Combine(layout.Root, path))))
            .Select(m => Regex.Match(m.Value, """\sVersion="([^"]*)" """.TrimEnd(), RegexOptions.IgnoreCase).Groups[1].Value).Where(ToolManifest.Exact)
            .Order(Comparer<string>.Create(Releases.Compare)).FirstOrDefault();

    // The app, with its IzzyBlazor version for the warnings of what an item needs.
    static ProjectInfo WithVersion(ProjectInfo project) => project with
    {
        OlderThan = version => AppVersion(AppLayout.Of(project)) is { } has && Releases.Compare(has, version) < 0 ? has : null,
    };

    // The versions izzy upgrade moves: each IzzyBlazor package reference (or central version) to the target, and
    // the app's own izzy in its tool manifest. The oldest version found is where the app comes from.
    /// <param name="Unread">A version izzy can't read (0.1.0-*, $(IzzyVersion)) is left to change by hand.</param>
    sealed record VersionMove(ProjectInfo Project, AppLayout Layout, ProjectInfo Files, List<TextInsert> Inserts, List<string> Warnings, string? From, bool Unread);

    VersionMove MoveVersions(ProjectInfo project, string target)
    {
        // The versions and the tool manifest are the solution's: a server-only app's are in the folder above its project.
        var layout = AppLayout.Of(project);
        var root = layout.Root;
        var files = project with { Directory = root, ReadFile = ProjectInfo.Reader(root) };
        var inserts = new List<TextInsert>();
        var warnings = new List<string>();
        var unversioned = new List<string>();
        string? from = null;
        var referenced = false;
        var central = false;
        var unread = false;
        foreach (var path in layout.VersionFiles)
        {
            var text = File.ReadAllText(Path.Combine(root, path));
            foreach (Match reference in PackageElements(text))
            {
                var isReference = reference.Groups[1].Value.Equals("PackageReference", StringComparison.OrdinalIgnoreCase);
                referenced |= isReference;
                central |= !isReference;
                if (Regex.Match(reference.Value, """\sVersion="([^"]*)" """.TrimEnd(), RegexOptions.IgnoreCase) is not { Success: true } version)
                {
                    if (isReference) unversioned.Add(path);
                    continue;
                }
                var at = version.Groups[1];
                if (!ToolManifest.Exact(at.Value))
                {
                    warnings.Add($"{path} sets {reference.Groups[2].Value}'s version as {at.Value}, which izzy leaves as it is: change it by hand.");
                    unread = true;
                    continue;
                }
                if (from is null || Releases.Compare(at.Value, from) < 0) from = at.Value;
                if (at.Value != target) inserts.Add(new TextInsert(path, reference.Index + at.Index, target, Generation.Inserts.Hash(text)) { Length = at.Length });
            }
        }
        if (!referenced)
            throw new UsageException($"{project.Name} doesn't reference the IzzyBlazor package, so there is nothing to upgrade in it. izzy init sets IzzyBlazor up in an app.");
        if (unversioned.Count > 0 && !central)
            warnings.Add($"{string.Join(", ", unversioned.Distinct())} references IzzyBlazor with its version set somewhere izzy didn't find: set it to {target} there.");
        // The app's own izzy moves with its library. An app with no manifest, or one without izzy, gets none here.
        // The manifest dotnet izzy finds from the server project's folder, in the solution.
        if (ToolManifest.Change(p => files.ReadFile(layout.ManifestFolder + p), target) is { Insert: { Length: > 0 } tool }) inserts.Add(tool with { Path = layout.ManifestFolder + tool.Path });
        return new VersionMove(project, layout, files, inserts, warnings, from, unread || unversioned.Count > 0 && !central);
    }

    // Preview as a role in an app that has a login and was made before the starters had it: what izzy preview add
    // writes, with its files' paths from the layout's root. None when the app has it, has no login, moves to a release
    // without it, or said no (--no-preview, or izzy init's own setting).
    (List<TextInsert> Inserts, string? Warning) PreviewWithMove(ProjectInfo project, AppLayout layout, string target, bool wanted)
    {
        if (!wanted || Releases.Compare(target, AppPreview.FirstVersion) < 0 || project.ReadFile(project.Host + "Program.cs") is null) return ([], null);
        try
        {
            if ((JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] as JsonArray ?? [])
                .Any(i => (string?)i?["id"] == "init" && i?["settings"]?["Preview"]?.ToString() == "false")) return ([], null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        var state = AppPreview.Read(project);
        if (!state.Login || state.Installed) return ([], null);
        try
        {
            var folder = Path.GetRelativePath(layout.Root, project.Directory!).Replace('\\', '/');
            return ([.. AppPreview.Changes(state).Select(i => folder == "." ? i : i with { Path = $"{folder}/{i.Path}" })], null);
        }
        catch (UsageException e)
        {
            return ([], $"Preview as a role wasn't set up: {e.Message}");
        }
    }

    // What a move adds to the app besides versions, for its JSON.
    static JsonArray Adds(IReadOnlyList<TextInsert> preview) => preview.Count == 0 ? [] :
        [new JsonObject { ["id"] = "preview", ["paths"] = new JsonArray([.. preview.Select(i => i.Path).Distinct().Select(p => (JsonNode)p)]), ["message"] = PreviewAdded }];

    const string PreviewAdded = "Preview as a role (AddIzzyPreview and UseIzzyPreview), so the VS Code preview and izzy audit --as can show the app as a role, an account or signed out. It runs only in Development. --no-preview leaves it out.";

    // izzy upgrade: moves the app to a release (the newest, or --to), with what the releases in between renamed
    // or removed. Without --apply it is the plan and writes nothing: the versions it would move and every use of
    // a renamed or removed name, by file and line, CSS variables too (free). --apply moves the IzzyBlazor packages
    // and the app's izzy, and with IzzyBlazor Pro renames what has a new name; the rest is listed to change by hand.
    // An izzy older than the release doesn't know its renames: it moves the versions, keeps where the app came
    // from in .izzy/upgrade.json, and the new izzy finishes with izzy upgrade --apply again.
    // izzy upgrade --plan (Pro): what the move needs before it moves (PlanMove).
    int Upgrade(Args args)
    {
        const string usage = "izzy upgrade [--to <version>] [--apply] [--from <version>] [--no-build] [--no-preview] [--project <path>] [--dry-run] [--diff] [--json], or izzy upgrade --plan [--to <version>] [--no-restore] [--project <path>] [--json]";
        Words(args, 1, usage);
        var from = args.Take("from");
        var to = args.Take("to");
        var folder = args.Take("project");
        var apply = args.Switch("apply");
        var plan = args.Switch("plan");
        var restore = !args.Switch("no-restore");
        var build = !args.Switch("no-build");
        var previews = !args.Switch("no-preview");
        if (args.Has("global")) throw new UsageException("izzy upgrade moves an app. To update the izzy on this machine: dotnet tool update -g IzzyBlazor.Cli --prerelease");
        var flags = Flags(args);
        NoSettings(args);
        foreach (var (name, version) in new[] { ("from", from), ("to", to) })
        {
            if (version is not null && !ToolManifest.Exact(version)) throw new UsageException($"--{name} takes a version, such as 0.1.0: \"{version}\" isn't one.");
        }
        if (plan && apply) throw new UsageException("--plan says what a move would take and changes nothing, so it takes no --apply. To move the app: izzy upgrade --apply.");
        if (!restore && !plan) throw new UsageException("--no-restore skips the trial restore of izzy upgrade --plan, so it goes with --plan.");
        string csproj;
        try { csproj = FindProject(folder); }
        catch (UsageException e) when (folder is null && e.Message == NoProjectHere)
        {
            throw new UsageException("izzy upgrade moves an app's IzzyBlazor: run it in the app's folder, or give --project. To update the izzy on this machine: dotnet tool update -g IzzyBlazor.Cli --prerelease");
        }
        var app = ProjectInfo.FromProject(csproj);
        if (plan)
        {
            if (!HasPro)
            {
                error.WriteLine("izzy upgrade --plan comes with IzzyBlazor Pro. izzy upgrade, without it, lists the versions it moves and what the releases renamed or removed. If your account has Pro, run izzy login.");
                return 3;
            }
            return PlanMove(app, from, to, restore, previews, flags.Json);
        }

        var target = to ?? (releases ?? Releases.FromEnvironment()).Latest(TimeSpan.FromSeconds(10))
            ?? throw new GenerationException("izzy couldn't reach nuget.org to see the newest release. Try again, or name one: izzy upgrade --to <version>.");
        var move = MoveVersions(app, target);
        var (project, layout, files) = (move.Project, move.Layout, move.Files);
        var root = layout.Root;
        var warnings = move.Warnings;
        // Where the renames start: --from, or the release an earlier run recorded; else every release up to the
        // target, so an app still using a name its own release renamed hears of it too (what izzy check did).
        var start = from ?? RecordedFrom(project.Directory!);
        // This izzy knows the renames up to its own release.
        var known = Releases.Compare(target, Generator.IzzyBlazorVersion) > 0 ? Generator.IzzyBlazorVersion : target;
        var unknown = known != target;
        if (unknown)
            warnings.Add(move.Inserts.Any(t => ToolManifest.Is(t.Path))
                ? $"This izzy is {Generator.IzzyBlazorVersion}, and doesn't know what the releases after it renamed or removed. --apply moves the app's izzy too; run dotnet izzy upgrade --apply again after it, and the new izzy finishes."
                : $"This izzy is {Generator.IzzyBlazorVersion}, and doesn't know what the releases after it renamed or removed. Update it (dotnet tool update -g IzzyBlazor.Cli --prerelease), then run izzy upgrade --apply again.");
        var between = !File.Exists(ReleaseChanges.Beside) ? [] : start is null ? Changes.UpTo(known) : Releases.Compare(start, known) < 0 ? Changes.Between(start, known) : [];
        var uses = new List<ChangeUse>();
        foreach (var path in between.Count == 0 ? [] : layout.CodeFiles())
        {
            try
            {
                uses.AddRange(ReleaseChanges.Find(path, File.ReadAllText(Path.Combine(root, path)), between, Library));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"izzy couldn't read {path}, so it skipped it.");
            }
        }
        var pro = HasPro;
        // The renames are Pro's; without it they're listed.
        var fixes = pro ? uses.Where(u => u.Fix is not null).Select(u => u.Fix!).DistinctBy(f => (f.Path, f.Offset)).ToList() : [];
        var found = uses.Where(u => !u.Closing).ToList();
        var byHand = found.Count(u => u.Fix is null || !pro);
        // With the library's move, never by itself: an app already on the release keeps what it has.
        var (preview, noPreview) = PreviewWithMove(project, layout, target, previews && move.Inserts.Any(i => !ToolManifest.Is(i.Path)));
        if (noPreview is not null) warnings.Add(noPreview);
        var changeset = new Changeset { Creates = [], Inserts = [.. move.Inserts, .. fixes, .. preview], Packages = [], Conflicts = [], Warnings = warnings };
        Expect(changeset);
        var write = apply && !flags.DryRun && changeset.Inserts.Count > 0;
        // Written first: a file that can't be written ends the command before it says anything was.
        if (write) ChangesetWriter.Apply(changeset, root);
        // What's left for a later run: renames without Pro, or the releases this izzy doesn't know.
        if (apply && !flags.DryRun)
        {
            var left = unknown || (!pro && found.Any(u => u.Fix is not null));
            if (left && (start ?? move.From) is { } came && Releases.Compare(came, target) < 0) RecordFrom(project.Directory!, came);
            else if (!left && File.Exists(UpgradeRecord(project.Directory!))) File.Delete(UpgradeRecord(project.Directory!));
        }
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changeset, files));
        if (flags.Json)
        {
            var json = ChangesetJson(changeset, write);
            json["from"] = move.From;
            json["to"] = target;
            json["renamesFrom"] = start;
            json["renamesTo"] = known;
            json["pro"] = pro;
            json["adds"] = Adds(preview);
            json["notes"] = new JsonArray(preview.Count > 0 ? [PreviewAdded] : []);
            json["changes"] = new JsonArray(between.Select(c => (JsonNode)c.Json()).ToArray());
            json["uses"] = new JsonArray(found.Select(u =>
            {
                var use = u.Change.Json();
                use["path"] = u.Path;
                use["line"] = u.Line;
                use["column"] = u.Column;
                use["offset"] = u.Offset;
                use["length"] = u.Length;
                use["renamed"] = pro && u.Fix is not null;
                return (JsonNode)use;
            }).ToArray());
            Print(json);
        }
        foreach (var warning in warnings) error.WriteLine($"warning: {warning}");
        if (write && move.Inserts.Any(i => ToolManifest.Is(i.Path))) Dotnet(root, flags.Json, "tool", "restore");
        var exit = write && build ? Build(project, flags.Json) : 0;
        if (flags.Json) return exit;

        if (move.Inserts.Count == 0 && found.Count == 0)
        {
            output.WriteLine(move.Unread
                ? $"izzy can't read the IzzyBlazor version {project.Name} sets, so it moved nothing: set it to {target} by hand."
                : $"Nothing to change: {project.Name} is on IzzyBlazor {target} and uses nothing a release before it renamed or removed.");
            return exit;
        }
        if (move.Inserts.Count > 0)
        {
            var versions = move.From is null ? $"to IzzyBlazor {target}" : $"from IzzyBlazor {move.From} to {target}";
            if (!flags.Diff) foreach (var path in move.Inserts.Select(i => i.Path).Distinct()) output.WriteLine($"{(write ? "Changed" : "Would change")} {path}");
            // Only the app's izzy moves when the package's version is one izzy can't read.
            output.WriteLine(move.Inserts.Any(i => !ToolManifest.Is(i.Path)) || !move.Unread
                ? $"{(write ? "Updated" : "Would update")} {project.Name} {versions}"
                : $"{(write ? "Updated" : "Would update")} {project.Name}'s izzy to {target}. Set its IzzyBlazor version to {target} by hand: izzy can't read it.");
        }
        if (preview.Count > 0) output.WriteLine($"{(write ? "Added" : "Would add")} to {preview[0].Path}: {PreviewAdded}");
        // With --diff the renames are in the diff: what's left is listed.
        foreach (var use in found.Where(u => !flags.Diff || !pro || u.Fix is null)) output.WriteLine($"{use.Path}:{use.Line}:{use.Column}  {use.Change.Line}");
        var renamable = found.Count(u => u.Fix is not null);
        if (pro && renamable > 0) output.WriteLine($"{(write ? "Renamed" : "Would rename")} {renamable} in {fixes.Select(f => f.Path).Distinct().Count()} {(fixes.Select(f => f.Path).Distinct().Count() == 1 ? "file" : "files")}.");
        if (!pro && renamable > 0) output.WriteLine($"{renamable} {(renamable == 1 ? "has" : "have")} a new name: IzzyBlazor Pro's izzy upgrade --apply makes the {(renamable == 1 ? "rename" : "renames")}, or change {(renamable == 1 ? "it" : "them")} by hand.");
        var noName = found.Count(u => u.Fix is null);
        if (noName > 0) output.WriteLine($"{noName} to change by hand: {(noName == 1 ? "it has" : "they have")} no plain new name.");
        if (found.Any(u => u.Change.Of is "component" or "base" && u.Change.Member is not null))
            output.WriteLine("Razor takes an old parameter name without a warning, and the page fails when it's opened.");
        // --apply has something to write: the versions, or Pro's renames.
        if (!apply && changeset.Inserts.Count > 0)
            output.WriteLine($"Nothing was written. To make the {(move.Inserts.Count > 0 ? "move" : "renames")}: izzy upgrade --apply{(to is null ? "" : $" --to {to}")}");
        else if (apply && flags.Diff && changeset.Inserts.Count > 0)
            output.WriteLine($"Nothing was written: --diff only shows the changes. To make them, run it again without --diff: izzy upgrade --apply{(to is null ? "" : $" --to {to}")}");
        else if (apply && !flags.DryRun && changeset.Inserts.Count == 0 && found.Count > 0)
            output.WriteLine(!pro && renamable > 0
                ? $"Nothing was written: the renames come with IzzyBlazor Pro. {(account is { SignedIn: false } ? "If your account has Pro, run izzy login; otherwise change" : "Change")} what's listed by hand."
                : "Nothing was written: change what's listed by hand.");
        else if (write) output.WriteLine($"What changed in each release: {Releases.Notes}");
        return exit;
    }
    // izzy upgrade --plan: what moving the app to a release takes, before it moves. Its IzzyBlazor packages and
    // izzy in its tool manifest; what the release needs (framework, packages) and whether the app has it; what
    // the person must change that izzy upgrade --apply doesn't (global.json, Dockerfiles, CI, packages that move with
    // .NET, and what a trial restore refuses); what it couldn't check; and the uses of what the releases in
    // between renamed or removed. Writes nothing.
    int PlanMove(ProjectInfo project, string? from, string? to, bool restore, bool previews, bool json)
    {
        var layout = AppLayout.Of(project);
        var root = layout.Root;
        var files = layout.VersionFiles;
        var warnings = new List<string>();
        var packages = new List<(string Kind, string Id, UpgradePlan.Place At)>();
        var projects = new List<string>();
        string? oldest = null;
        foreach (var path in files)
        {
            var text = File.ReadAllText(Path.Combine(root, path));
            foreach (Match reference in PackageElements(text))
            {
                if (reference.Groups[1].Value.Equals("PackageReference", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) projects.Add(path);
                if (Regex.Match(reference.Value, """\sVersion="([^"]*)" """.TrimEnd(), RegexOptions.IgnoreCase) is not { Success: true } version) continue;
                var value = version.Groups[1].Value;
                packages.Add(("package", reference.Groups[2].Value, new(path, UpgradePlan.LineOf(text, reference.Index + version.Groups[1].Index), value)));
                if (!ToolManifest.Exact(value)) warnings.Add($"{path} sets {reference.Groups[2].Value}'s version as {value}, which izzy upgrade leaves as it is: change it by hand.");
                else if (oldest is null || Releases.Compare(value, oldest) < 0) oldest = value;
            }
        }
        if (projects.Count == 0)
            throw new UsageException($"{project.Name} doesn't reference the IzzyBlazor package, so there is nothing to plan. izzy init sets IzzyBlazor up in an app.");
        projects = projects.Distinct().ToList();
        from ??= oldest;
        to ??= (releases ?? Releases.FromEnvironment()).Latest(TimeSpan.FromSeconds(10))
            ?? throw new GenerationException("izzy couldn't reach nuget.org to see the newest release. Try again, or name one: izzy upgrade --plan --to <version>.");
        // The manifest izzy upgrade moves: the solution's own, not one in a folder above it.
        if (layout.Manifest is { } manifestPath && ToolManifest.Pinned(Path.GetDirectoryName(Path.Combine(root, manifestPath))!) is { } tool
            && File.ReadAllText(tool.File) is var manifest)
        {
            var entry = manifest.IndexOf("izzyblazor.cli", StringComparison.OrdinalIgnoreCase);
            var at = entry < 0 ? 0 : manifest.IndexOf($"\"{tool.Version}\"", entry, StringComparison.Ordinal);
            packages.Add(("tool", "IzzyBlazor.Cli", new(Path.GetRelativePath(root, tool.File).Replace('\\', '/'), UpgradePlan.LineOf(manifest, Math.Max(at, 0)), tool.Version)));
        }
        if (Releases.Compare(Generator.IzzyBlazorVersion, to) < 0)
            warnings.Add($"This izzy is {Generator.IzzyBlazorVersion}, and doesn't know what the releases after it renamed or removed. To update it: dotnet tool update -g IzzyBlazor.Cli --prerelease");

        var needs = Requirements(to);
        var requires = new JsonArray();
        var needsYou = new List<PlanFinding>();
        var notChecked = new List<PlanFinding>();
        var moves = false;
        if (needs is null)
            notChecked.Add(new("requirements", null, null, $"izzy couldn't read what IzzyBlazor {to} needs of an app: this izzy is older than it, and izzy couldn't download its package. Update izzy, then plan again."));
        else
        {
            var frameworks = UpgradePlan.Frameworks(root, projects);
            var met = true;
            foreach (var place in frameworks)
                foreach (var framework in place.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (UpgradePlan.Major(framework) is { } major) { moves |= major < needs.Major; met &= major >= needs.Major; }
                    else if (framework.Contains("$(", StringComparison.Ordinal))
                        notChecked.Add(new("framework", place.Path, place.Line, $"The target framework is set by a property ({framework}), so whether it's {needs.Framework} or newer wasn't checked."));
                    else met = false;
                }
            requires.Add(new JsonObject
            {
                ["kind"] = "framework", ["name"] = needs.Framework, ["reason"] = needs.Reason, ["met"] = met,
                ["have"] = new JsonArray(frameworks.Select(f => (JsonNode)f.Json()).ToArray()),
            });
            var references = UpgradePlan.References(root, files);
            foreach (var package in needs.Packages)
            {
                var have = references.Where(r => r.Id.Equals(package.Id, StringComparison.OrdinalIgnoreCase)).Select(r => r.At).ToList();
                // A floating version, a range or a property can't be compared: said, and left out of met.
                foreach (var h in have.Where(h => UpgradePlan.Exact(h.Value) is null))
                    notChecked.Add(new("package", h.Path, h.Line, $"{package.Id}'s version is {h.Value}, so whether it's {package.Version} or newer wasn't checked."));
                requires.Add(new JsonObject
                {
                    ["kind"] = "package", ["name"] = package.Id, ["version"] = package.Version, ["reason"] = package.Reason,
                    ["met"] = have.All(h => UpgradePlan.Exact(h.Value) is not { } given || Releases.Compare(given, package.Version) >= 0),
                    ["have"] = new JsonArray(have.Select(h => (JsonNode)h.Json()).ToArray()),
                });
            }
            needsYou.AddRange(UpgradePlan.Pins(root, needs.Major, needs.Framework));
            if (moves)
            {
                // ASP.NET Core's, EF Core's and the Extensions' packages are released with .NET, a version each.
                foreach (var (id, at) in references.Where(r => (r.Id.StartsWith("Microsoft.AspNetCore.", StringComparison.OrdinalIgnoreCase) || r.Id.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) || r.Id.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase))
                             && !needs.Packages.Any(p => p.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase))))
                    // Its .NET version is the first number, floating (9.*) or not.
                    if (int.TryParse(at.Value.Trim().Split('.', '-', '*')[0], out var major) && major < needs.Major)
                        needsYou.Add(new("package", at.Path, at.Line, $"{id} {at.Value} is released with .NET {major}: move it to the newest {needs.Major}.0 release with the framework."));
                notChecked.Add(new("hosting", null, null, $"Where the app runs (a server, App Service, a container platform) needs the .NET {needs.Major} runtime, which izzy can't see from here."));
            }
        }
        bool? restored = null;
        if (!restore)
            notChecked.Add(new("restore", null, null, "The trial restore was skipped (--no-restore), so whether every package supports the new versions wasn't checked."));
        else
        {
            var trial = UpgradePlan.Restore(root, files, (_, text) => UpgradePlan.Move(text, to, needs), TimeSpan.FromMinutes(3));
            needsYou.AddRange(trial.NeedsYou);
            notChecked.AddRange(trial.Unchecked);
            restored = trial.NeedsYou.Count == 0 && trial.Unchecked.Count == 0;
        }

        var (preview, noPreview) = PreviewWithMove(project, layout, to, previews && from != to);
        if (noPreview is not null) warnings.Add(noPreview);
        // What the releases in between renamed or removed, and where the app uses it: izzy upgrade's work after the move.
        var between = from is not null && Releases.Compare(from, to) < 0 ? Changes.Between(from, to) : [];
        var uses = new List<ChangeUse>();
        foreach (var path in between.Count == 0 ? [] : layout.CodeFiles())
        {
            try { uses.AddRange(ReleaseChanges.Find(path, File.ReadAllText(Path.Combine(root, path)), between, Library).Where(u => !u.Closing)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warnings.Add($"izzy couldn't read {path}, so it skipped it."); }
        }

        foreach (var warning in warnings) error.WriteLine($"warning: {warning}");
        if (json)
        {
            Print(new JsonObject
            {
                ["from"] = from,
                ["to"] = to,
                ["izzy"] = Generator.IzzyBlazorVersion,
                ["packages"] = new JsonArray(packages.Select(p =>
                {
                    var package = p.At.Json();
                    package["kind"] = p.Kind;
                    package["id"] = p.Id;
                    package["version"] = p.At.Value;
                    package.Remove("value");
                    package["to"] = ToolManifest.Exact(p.At.Value) ? to : null;
                    return (JsonNode)package;
                }).ToArray()),
                ["requires"] = requires,
                ["needsYou"] = new JsonArray(needsYou.Select(n => (JsonNode)n.Json()).ToArray()),
                ["unchecked"] = new JsonArray(notChecked.Select(n => (JsonNode)n.Json()).ToArray()),
                ["restored"] = restored,
                ["adds"] = Adds(preview),
                ["changes"] = new JsonArray(between.Select(c => (JsonNode)c.Json()).ToArray()),
                ["uses"] = new JsonArray(uses.Select(u =>
                {
                    var use = u.Change.Json();
                    use["path"] = u.Path;
                    use["line"] = u.Line;
                    use["column"] = u.Column;
                    use["renamed"] = u.Fix is not null;
                    return (JsonNode)use;
                }).ToArray()),
                ["warnings"] = new JsonArray(warnings.Select(w => (JsonNode)w).ToArray()),
                ["warningsDetail"] = WarningDetails.Of(warnings),
            });
            return 0;
        }

        static string Where(string? path, int? line) => path is null ? "" : line is null ? $"{path}  " : $"{path}:{line}  ";
        output.WriteLine(from == to ? $"{project.Name} is on IzzyBlazor {to}." : $"Moving {project.Name} from IzzyBlazor {from} to {to}:");
        foreach (var (kind, id, at) in packages.Where(p => p.At.Value != to))
            output.WriteLine($"  {Where(at.Path, at.Line)}{(kind == "tool" ? "izzy" : id)} {at.Value}{(ToolManifest.Exact(at.Value) ? $" → {to}" : " (by hand)")}");
        if (needs is not null)
        {
            output.WriteLine($"IzzyBlazor {to} needs:");
            foreach (var need in requires.Select(r => r!.AsObject()))
            {
                var name = (string)need["kind"]! == "package" ? $"{need["name"]} {need["version"]} or newer" : $"{need["name"]} or newer";
                output.WriteLine($"  {name}: {((bool)need["met"]! ? "the app has it" : "the app doesn't have it")}. {need["reason"]}");
                if (!(bool)need["met"]!)
                    foreach (var have in need["have"]!.AsArray()) output.WriteLine($"    {have!["path"]}:{have["line"]}  {have["value"]}");
            }
        }
        if (needsYou.Count > 0)
        {
            output.WriteLine("For you to change (izzy upgrade --apply doesn't):");
            foreach (var finding in needsYou) output.WriteLine($"  {Where(finding.Path, finding.Line)}{finding.Message}");
        }
        if (preview.Count > 0) output.WriteLine($"izzy upgrade --apply adds to {preview[0].Path}: {PreviewAdded}");
        if (notChecked.Count > 0)
        {
            output.WriteLine("Not checked:");
            foreach (var finding in notChecked) output.WriteLine($"  {Where(finding.Path, finding.Line)}{finding.Message}");
        }
        if (restored == true) output.WriteLine("The trial restore at the new versions passed: NuGet refused no package.");
        if (uses.Count > 0)
            output.WriteLine($"The app uses {uses.Count} {(uses.Count == 1 ? "name" : "names")} the releases after {from} renamed or removed. After the move, izzy upgrade lists them and --apply renames what has a new name.");
        output.WriteLine(from == to ? "Nothing to move." : $"Nothing was changed. To move the app: izzy upgrade --apply --to {to}");
        return 0;
    }

    // What a release needs of an app: from its package where this machine has it, else this izzy's record when
    // the release isn't newer than izzy, else from its package on nuget.org. Null when none of those has it.
    Requirement? Requirements(string version)
    {
        const string entry = "tools/izzy/requirements.json";
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } given ? given : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var restored = Path.Combine(cache, "izzyblazor.core", version.ToLowerInvariant(), entry);
        try
        {
            if (File.Exists(restored) && Requirement.For(File.ReadAllText(restored), version) is { } packaged) return packaged;
            var beside = Path.Combine(AppContext.BaseDirectory, "requirements.json");
            if (Releases.Compare(version, Generator.IzzyBlazorVersion) <= 0 && File.Exists(beside)) return Requirement.For(File.ReadAllText(beside), version);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            var id = version.ToLowerInvariant();
            using var package = new MemoryStream(http.GetByteArrayAsync($"https://api.nuget.org/v3-flatcontainer/izzyblazor.core/{id}/izzyblazor.core.{id}.nupkg").GetAwaiter().GetResult());
            using var zip = new System.IO.Compression.ZipArchive(package);
            if (zip.GetEntry(entry) is not { } file) return null;
            using var reader = new StreamReader(file.Open());
            return Requirement.For(reader.ReadToEnd(), version);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The project files that may hold IzzyBlazor's version, from the app's folder.
    internal static IEnumerable<string> VersionFiles(string root) =>
        Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
            .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(f) is "Directory.Packages.props" or "Directory.Build.props")
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(p => !p.Split('/').Any(part => part is "bin" or "obj" or "node_modules" || part.StartsWith('.')))
            .Order(StringComparer.Ordinal);


    // IzzyBlazor into the app here: the init item over what Setup reads from the app, the full names of the
    // app's components named like ours, then a build, so a clash init couldn't fix is reported with its fix.
    int Init(Args args)
    {
        Words(args, 1, "izzy init");
        var build = !args.Switch("no-build");
        var project = Setup.Inspect(ProjectInfo.FromProject(FindProject(args.Take("project"))));
        var flags = Flags(args);
        var item = Catalog["init"];
        var settings = Settings(item.Manifest, args);
        var blazor = (bool)project.Facts["Blazor"];
        var warnings = new List<string>();
        var appRazor = project.ReadFile(project.Host + "Components/App.razor") ?? "";
        if (blazor && settings.Remove("Interactivity", out var interactivity))
        {
            // Init's own Blazor root, from an earlier run: the same command again is fine, a new mode is by hand.
            if (!appRazor.Contains("from izzy init", StringComparison.Ordinal))
                throw new UsageException($"{project.Name} is a Blazor Web App, which keeps its own render modes: --interactivity is for MVC and Razor Pages apps.");
            var program = project.ReadFile(project.Host + "Program.cs") ?? "";
            if (interactivity.Equals("Server", StringComparison.OrdinalIgnoreCase) && !program.Contains("AddInteractiveServerComponents", StringComparison.Ordinal))
                warnings.Add("IzzyBlazor is set up here already, with every page static. For pages interactive over a circuit, add .AddInteractiveServerComponents() after AddRazorComponents() and .AddInteractiveServerRenderMode() after MapRazorComponents<App>() in Program.cs.");
        }
        if ((bool)project.Facts["HasTheme"] && (settings.ContainsKey("Preset") || settings.ContainsKey("Brand")))
            warnings.Add("App.razor has an IzzyTheme already, so it wasn't changed: set Preset and Brand on it there.");

        var generated = Generator.Generate(item, settings, project);
        NoEditorFilesAlone(generated.Settings);
        warnings.InsertRange(0, generated.Warnings);
        // F5 in VS Code, as a new app has it, unless the app has a launch.json of its own.
        var launch = generated.Settings.GetValueOrDefault("NoEditorFiles") == "true" ? ([], [], []) : Setup.LaunchFiles(project);
        warnings.AddRange(launch.Warnings);
        if (blazor && !(bool)project.Facts["HasLayout"])
            warnings.Add("No layout found from the Router's DefaultLayout, so no ToastRegion was added: put <ToastRegion /> in your layout to show toasts.");
        if (blazor && Setup.UnlayeredElementRules(project) is { Count: > 0 } rules)
            warnings.Add($"{project.Host}wwwroot/app.css styles elements outside a cascade layer, so they win over IzzyBlazor's components: {string.Join("; ", rules)}. "
                // Bootstrap in a layer now, or from this run.
                + (project.ReadFile(project.Host + "wwwroot/app.css")!.Contains("layer(bootstrap)", StringComparison.Ordinal)
                    || (bool)project.Facts["BootstrapLinked"] && (bool)project.Facts["AppCss"] && generated.Settings["KeepCss"] == "false"
                    ? "Move them into @layer bootstrap { } in app.css to keep them for your pages"
                    : "Remove them, or keep them only for the pages that need them")
                + ": https://izzyblazor.com/docs/get-started/existing-app#keep-bootstrap");
        // --mcp: the agent files are izzy agent's to write, which keeps what a settings file of the user's has.
        var agent = generated.Settings.GetValueOrDefault("Mcp") == "true";
        var configs = generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Where(c => c.EndsWith("mcp.json", StringComparison.Ordinal)).ToList();
        // izzy as a tool of the app, at the version of the IzzyBlazor it references (this izzy's, when init adds it).
        var library = ProjectVersion(Path.Combine(project.Directory!, project.Host)) is { } referenced && ToolManifest.Exact(referenced) ? referenced : Generator.IzzyBlazorVersion;
        var tool = ToolManifest.Change(project.ReadFile, library);
        if (tool.Warning is not null) warnings.Add(tool.Warning);
        // Preview as a role, as izzy preview add writes it, in an app with login.
        var preview = new List<TextInsert>();
        if (generated.Settings.GetValueOrDefault("Preview") == "true" && AppPreview.Read(project) is { Login: true } previewState)
            try
            {
                preview = AppPreview.Changes(previewState);
                // The app's own IzzyBlazor, when it has one; else this izzy's, which init adds.
                if (preview.Count > 0 && AppPreview.TooOld(ProjectVersion(Path.Combine(project.Directory!, project.Host))) is { } old) throw new UsageException(old);
            }
            catch (UsageException e)
            {
                preview = [];
                warnings.Add($"Preview as a role wasn't set up: {e.Message}");
            }
        var changes = new Changeset
        {
            Creates = [.. generated.Creates.Where(c => !configs.Contains(c.Path)), .. launch.Creates, .. tool.Create is null ? Array.Empty<FileCreate>() : [tool.Create]],
            Inserts = [.. generated.Inserts, .. Setup.QualifyClashes(project), .. launch.Inserts, .. tool.Insert is null ? Array.Empty<TextInsert>() : [tool.Insert], .. preview],
            // A package the project has already is nothing to do.
            Packages = [.. generated.Packages.Where(p => !References(Path.Combine(project.Directory!, p.Project), p.Id))],
            Conflicts = [.. generated.Conflicts.Except(configs)],
            Warnings = warnings,
            Settings = generated.Settings,
        };
        var writes = !flags.DryRun && (changes.Conflicts.Count == 0 || flags.Overwrite)
            && (changes.Creates.Count > 0 || changes.Inserts.Count > 0 || changes.Packages.Count > 0);
        var exit = Finish(item, changes, project, project.Directory!, existing: true, flags, app: AppFoundJson(project));
        if (exit == 0 && agent) AgentFiles.Write(project.Directory!, flags.DryRun, flags.Json ? TextWriter.Null : output, error);
        return exit == 0 && writes && build ? Build(project, flags.Json) : exit;
    }

    // What izzy init found in the app, for its JSON and init --help --json: kind, framework, the stylesheet libraries it
    // links, whether it logs people in, and why init can't set it up, when it can't.
    static JsonObject AppFoundJson(ProjectInfo project)
    {
        var found = Setup.Found(project);
        return new JsonObject
        {
            ["kind"] = found.Kind,
            ["framework"] = found.Framework,
            ["styles"] = new JsonArray([.. found.Styles.Select(s => (JsonNode)new JsonObject { ["name"] = s.Name, ["version"] = s.Version, ["file"] = s.File })]),
            ["login"] = Crud.SignsIn(project.ReadFile(project.Host + "Program.cs") ?? ""),
            ["reason"] = found.Reason,
        };
    }

    // --mcp writes the MCP settings and the skill, which --no-editor-files leaves out.
    static void NoEditorFilesAlone(IReadOnlyDictionary<string, string> settings)
    {
        if (settings.GetValueOrDefault("Mcp") == "true" && settings.GetValueOrDefault("NoEditorFiles") == "true")
            throw new UsageException("--mcp writes editor files (the MCP settings and the skill), and --no-editor-files leaves every editor file out: give one of them.");
    }

    static bool References(string folder, string package) =>
        Directory.GetFiles(folder, "*.csproj").FirstOrDefault() is { } csproj
        && Regex.IsMatch(File.ReadAllText(csproj), $"Include=\"{Regex.Escape(package)}\"", RegexOptions.IgnoreCase);

    // dotnet build of the server project (and the .Client one it references); a failure prints its errors,
    // and the fix for a name clash.
    int Build(ProjectInfo project, bool quiet)
    {
        var csproj = Path.Combine(project.Directory!, project.Host, project.Name + ".csproj");
        using var process = DotnetHost.Start(project.Directory!, ["build", csproj, "-nologo", "-v", "q"], "so the app wasn't built. The changes above were written: run dotnet build yourself.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode == 0)
        {
            if (!quiet) output.WriteLine($"Built {project.Name}");
            return 0;
        }
        // Each error once, its file from the app's folder, without the project it came from.
        var root = Path.GetFullPath(project.Directory!).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var errors = (stdout.Result + stderr.Result).Split('\n').Select(l => l.Trim())
            .Where(l => l.Contains(": error ", StringComparison.Ordinal))
            .Select(l => Regex.Replace(l.Replace(root, "", StringComparison.OrdinalIgnoreCase), @"\s*\[[^\]]+\.csproj\]$", ""))
            .Distinct().ToList();
        error.WriteLine($"{project.Name} doesn't build now:");
        foreach (var line in errors.Take(10)) error.WriteLine("  " + line);
        if (errors.Count == 0) error.WriteLine(stdout.Result + stderr.Result);
        if (errors.Any(e => e.Contains("RZ9985", StringComparison.Ordinal)))
            error.WriteLine("A component of yours has the name of one of IzzyBlazor's. Rename yours, or write its full name where you use it (<MyApp.Components.Layout.NavMenu />): https://izzyblazor.com/docs/get-started/existing-app#name-clashes");
        if (errors.Any(e => e.Contains("CS0104", StringComparison.Ordinal)))
            error.WriteLine("A type of yours has the name of one of IzzyBlazor's, such as Status. Qualify one where it's used (IzzyBlazor.Status.Success), or add an alias to _Imports.razor (@using Status = IzzyBlazor.Status): https://izzyblazor.com/docs/get-started/existing-app#name-clashes");
        return 1;
    }

    // Shows or writes a changeset, then adds packages, restores and records the item.
    /// <param name="records">Each item the changeset makes, when it makes several (add crud over several models): each is recorded on its own.</param>
    /// <param name="app">izzy init's: what it found in the app, which its JSON carries as <c>app</c>.</param>
    int Finish(ItemDefinition item, Changeset changes, ProjectInfo project, string directory, bool existing, (bool Json, bool DryRun, bool Diff, bool Overwrite) flags,
        IReadOnlyList<Changeset>? records = null, JsonObject? app = null)
    {
        Expect(changes);
        var blocked = changes.Conflicts.Count > 0 && !flags.Overwrite;
        var write = !flags.DryRun && !blocked;
        if (flags.Diff) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, item.Manifest);
            if (app is not null) json["app"] = app;
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (blocked)
        {
            error.WriteLine($"These files exist with other content, so nothing was written: {string.Join(", ", changes.Conflicts)}. Compare them with --diff, or replace them with --overwrite.");
            return 2;
        }
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && changes.Packages.Count == 0)
        {
            // A block the page has one of already (a layout's footer), as its warning said.
            if (changes.Warnings.Any(w => w.Contains("so nothing was added", StringComparison.Ordinal))) return 2;
            // An item with no file of its own and no page named (a block with no usual place, without --at) was printed above.
            if (!flags.Json && !changes.Warnings.Any(w => w.Contains("isn't placed on a page", StringComparison.Ordinal)))
                output.WriteLine(item.Manifest.Kind == ItemKind.Setup
                    ? "Nothing to change: IzzyBlazor is set up here."
                    : $"Nothing to change: {item.Manifest.Id} is already there with these settings.");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }

        ChangesetWriter.Apply(changes, directory, flags.Overwrite);
        var quiet = flags.Json;
        if (!quiet) Summary(changes, "Created", "Changed", "Added package");
        // A new starter's packages are in the project files it wrote; an existing app's go in the project each names.
        if (existing) AddPackages(directory, changes, quiet);
        if (changes.Restore && !Dotnet(directory, quiet, "restore") && !existing) _restoreFailed = true;
        // The app's own izzy, from its tool manifest: with a new app's packages, or when init put it there.
        if ((changes.Restore || existing) && changes.Creates.Select(c => c.Path).Concat(changes.Inserts.Select(i => i.Path)).Any(ToolManifest.Is))
            Dotnet(directory, quiet, "tool", "restore");
        foreach (var record in records ?? [changes]) Record(directory, item.Manifest, record);
        // A new app says where to go next: its README has how to run it, what was made and, where it has
        // accounts, how to log in.
        if (_restoreFailed)
        {
            var folder = Path.GetRelativePath(workingDirectory, directory);
            error.WriteLine($"izzy made the app, but dotnet restore failed. Fix what it says above, then run dotnet restore {(folder == "." ? "here" : $"in {folder}")}.");
        }
        else if (!quiet && !existing && changes.Creates.Any(c => c.Path == "README.md"))
        {
            var folder = Path.GetRelativePath(Environment.CurrentDirectory, directory);
            output.WriteLine();
            output.WriteLine(folder == "." ? "Next: open README.md." : $"Next: cd {folder}, then open README.md.");
            output.WriteLine("It says how to run the app, what was made and where to go from here.");
        }
        return 0;
    }

    // A changeset's packages, each in the project it names, with dotnet add package when that project hasn't it.
    void AddPackages(string directory, Changeset changes, bool quiet)
    {
        foreach (var package in changes.Packages)
        {
            var folder = Path.Combine(directory, package.Project);
            var csproj = Directory.GetFiles(folder, "*.csproj").FirstOrDefault()
                ?? throw new UsageException($"No .csproj file in {package.Project} for {package.Id}.");
            if (!Regex.IsMatch(File.ReadAllText(csproj), $"Include=\"{Regex.Escape(package.Id)}\"", RegexOptions.IgnoreCase))
                Dotnet(directory, quiet, "add", csproj, "package", package.Id, "--version", package.Version);
        }
    }

    void Summary(Changeset changes, string create, string change, string package)
    {
        foreach (var c in changes.Creates) output.WriteLine($"{create} {c.Path}");
        foreach (var path in changes.Inserts.Select(i => i.Path).Distinct()) output.WriteLine($"{change} {path}");
        foreach (var path in changes.Deletes) output.WriteLine($"{(create.StartsWith("Would", StringComparison.Ordinal) ? "Would delete" : "Deleted")} {path}");
        foreach (var p in changes.Packages) output.WriteLine($"{package} {p.Id} {p.Version}");
    }

    // .izzy/items.json: each item made here, with its version and settings, for izzy upgrade to start from; a key
    // to name it by, and the files it created (its main one first) and changed. A new app's entry has no files:
    // they'd be the whole app.
    static void Record(string directory, ItemManifest item, Changeset changes)
    {
        var settings = changes.Settings;
        var id = item.Id;
        var path = Path.Combine(directory, ".izzy", "items.json");
        JsonObject root;
        try
        {
            root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : [];
        }
        catch (JsonException)
        {
            // The files are written by now. A record that doesn't parse is the user's to mend: it is kept as it is.
            throw new UsageException(".izzy/items.json isn't valid JSON, so this item wasn't recorded in it. The files above were written.");
        }
        if (root["items"] is not JsonArray items) root["items"] = items = [];
        string? key = null;
        // Each set of a model's pages (by Name) is recorded once, as its last run made it: running it again replaces its
        // entry, and keeps its key; another set of pages for the model gets its own.
        // The Users page is one per app: a run again replaces its entry.
        if (id is "users" or "audit-log" or "roles" or "notifications" or "notes" or "help-center" or "contact-form")
            foreach (var earlier in items.Where(i => (string?)i?["id"] == id).ToList())
            {
                key ??= (string?)earlier?["key"];
                items.Remove(earlier);
            }
        if (id == "crud" && settings.TryGetValue("Model", out var model))
            foreach (var earlier in items.Where(i => (string?)i?["id"] == "crud" && (string?)i?["settings"]?["Model"] == model
                && (string?)i?["settings"]?["Name"] == settings.GetValueOrDefault("Name")).ToList())
            {
                key ??= (string?)earlier?["key"];
                items.Remove(earlier);
            }
        // A reports page is one per model.
        if (id == "reports" && settings.TryGetValue("Model", out var reported))
            foreach (var earlier in items.Where(i => (string?)i?["id"] == id && (string?)i?["settings"]?["Model"] == reported).ToList())
            {
                key ??= (string?)earlier?["key"];
                items.Remove(earlier);
            }
        var taken = items.Select(i => (string?)i?["key"]).OfType<string>().ToHashSet();
        while (key is null || (taken.Contains(key) && id is not ("crud" or "users" or "audit-log" or "roles" or "notifications" or "notes" or "help-center" or "contact-form")))
            key = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));
        var entry = new JsonObject
        {
            ["key"] = key,
            ["id"] = id,
            ["version"] = Generator.IzzyBlazorVersion,
            ["settings"] = SettingsJson(settings, settings.Keys, item),
        };
        if (!item.Kind.MakesProject())
        {
            // Its main file first: a component or page's .razor, else the first file it made.
            var created = changes.Creates.Select(c => c.Path).Where(p => !p.StartsWith(".izzy/", StringComparison.Ordinal)).ToList();
            var main = created.FirstOrDefault(p => p.EndsWith(".razor", StringComparison.Ordinal));
            if (main is not null) created = [main, .. created.Where(p => p != main)];
            entry["files"] = new JsonArray(created.Select(p => (JsonNode)p).ToArray());
            entry["changed"] = new JsonArray(changes.Inserts.Select(i => i.Path).Distinct().Where(p => !created.Contains(p)).Select(p => (JsonNode)p).ToArray());
        }
        items.Add(entry);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(Json) + "\n");
    }

    bool Dotnet(string directory, bool quiet, params string[] arguments)
    {
        var command = $"dotnet {string.Join(' ', arguments)}";
        var where = Path.GetRelativePath(workingDirectory, directory) is var shown && shown == "." ? "this folder" : shown;
        using var process = DotnetHost.Start(directory, arguments, $"so {command} didn't run. The files above were written: run it yourself in {where}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
            error.WriteLine(arguments[0] == "tool"
                ? $"warning: {command} failed, so dotnet izzy isn't ready in this app yet. Run it again there:\n{stdout.Result}{stderr.Result}"
                : $"warning: {command} failed:\n{stdout.Result}{stderr.Result}");
        else if (!quiet && arguments[0] == "restore") output.WriteLine("Restored packages");
        else if (!quiet && arguments[0] == "tool") output.WriteLine("Restored izzy as a tool of the app: dotnet izzy runs it here");
        return process.ExitCode == 0;
    }

    // The item a command names by its kind and id (izzy show block hero). crud and init are named alone,
    // as their own commands name them. An id with no kind is answered with the command to type.
    // izzy add page list|details|form --help --json: the part whose settings are described, as crud's.
    string? _describedPart;

    ItemDefinition Item(Args args, string command, string usage)
    {
        if (args.Words.Count == 2)
        {
            if (!Catalog.Items.TryGetValue(args.Words[1], out var alone)) throw new UsageException($"Usage: {usage}");
            if (alone.Manifest.Kind == ItemKind.Service) throw ServiceItem(alone.Manifest);
            if (alone.Manifest.Kind == ItemKind.Setup || alone.Manifest.NamedAlone()) return alone;
            if (command == "izzy add" && alone.Manifest.Kind.MakesProject())
                throw new UsageException($"{alone.Manifest.Id} makes a new project: {alone.Manifest.NewCommand()} -n <name>.");
            throw new UsageException($"Say what {alone.Manifest.Id} is: {command} {alone.Manifest.Kind.ToString().ToLowerInvariant()} {alone.Manifest.Id}.");
        }
        Words(args, 3, usage);
        var item = Named(args.Words[1], args.Words[2], command, usage);
        if (item.Manifest.Kind == ItemKind.Service) throw ServiceItem(item.Manifest);
        if (item.Manifest.Kind == ItemKind.Setup || item.Manifest.NamedAlone())
            throw new UsageException($"{item.Manifest.Id} is named alone: {(command == "izzy add" ? item.Manifest.Kind == ItemKind.Setup ? "izzy init" : item.Manifest.AddCommand() : $"{command} {item.Manifest.Id}")}.");
        var kind = item.Manifest.Kind.ToString().ToLowerInvariant();
        if (!kind.Equals(args.Words[1], StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{item.Manifest.Id} is a {kind}: {command} {kind} {item.Manifest.Id}.");
        return item;
    }

    // The item a command names by its kind and id. One the catalog doesn't have is answered with that kind's ids (izzy
    // add block herro, izzy new starter x), and izzy add page Orders or izzy add razor OrderSummary with the --name command.
    ItemDefinition Named(string kindWord, string id, string command, string usage)
    {
        if (Catalog.Items.TryGetValue(id, out var item)) return item;
        var word = kindWord.ToLowerInvariant();
        var asName = Regex.IsMatch(id, @"^[A-Z][A-Za-z0-9_]*$");
        if (word == "razor" && command == "izzy add")
            throw new UsageException(asName ? $"A component named {id} is izzy add razor --name {id}." : "Usage: izzy add razor --name <Name>, such as izzy add razor --name OrderSummary.");
        if (!Enum.TryParse<ItemKind>(word, ignoreCase: true, out var kind) || kind is ItemKind.Setup or ItemKind.Service || int.TryParse(word, out _))
            throw new UsageException($"Usage: {usage}");
        var ids = string.Join(", ", Catalog.Items.Values.Where(i => i.Manifest.Kind == kind && !i.Manifest.NamedAlone()).Select(i => i.Manifest.Id).Order(StringComparer.Ordinal));
        var plural = kind switch { ItemKind.Page => "page templates", ItemKind.Layout => "page layouts", _ => word + "s" };
        if (kind == ItemKind.Page && command == "izzy add")
            throw new UsageException(asName
                ? $"A new page named {id} is izzy add page --name {id}. The {plural}: {ids}."
                : $"No page template \"{id}\". The {plural}: {ids}. A new page is izzy add page --name <Name>.");
        throw new UsageException($"No {(kind switch { ItemKind.Page => "page template", ItemKind.Layout => "page layout", _ => word })} \"{id}\". The {plural}: {ids}.");
    }

    // A service (email) is set up by its group's command, not added or shown as an item.
    static UsageException ServiceItem(ItemManifest manifest) =>
        new($"{manifest.Name} is set up with {manifest.AddCommand()}; izzy {manifest.Id} shows it.");

    static void Words(Args args, int count, string usage)
    {
        if (args.Words.Count != count) throw new UsageException($"Usage: {usage}");
    }

    (bool Json, bool DryRun, bool Diff, bool Overwrite) Flags(Args args)
    {
        _expect = args.Take("expect");
        if (_expect is not null && !Regex.IsMatch(_expect, "^[0-9a-fA-F]{64}$"))
            throw new UsageException($"--expect takes the hash a preview printed (--dry-run --json), not \"{_expect}\".");
        // --diff is a preview: it writes nothing, as --dry-run doesn't.
        var (json, dryRun, diff) = (args.Switch("json"), args.Switch("dry-run"), args.Switch("diff"));
        return (json, dryRun || diff, diff, args.Switch("overwrite"));
    }

    // --expect: the hash of the changes a preview showed. A run whose changes differ writes nothing.
    string? _expect;

    void Expect(Changeset changes)
    {
        if (_expect is not null && !_expect.Equals(changes.Hash(), StringComparison.OrdinalIgnoreCase))
            throw new PreviewChangedException();
    }

    static void NoSettings(Args args)
    {
        if (args.Options.Count > 0) throw new UsageException($"Unknown option --{args.Options[0].Name}. izzy help <command> lists its options.");
    }

    // What's left of the options are the item's settings, by option name.
    static Dictionary<string, string> Settings(ItemManifest manifest, Args args)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (option, value) in args.Options)
        {
            var p = manifest.Parameters.FirstOrDefault(p => p.Option.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? manifest.Parameters.FirstOrDefault(p => p.Name.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException($"{manifest.Id} has no setting --{option}. Settings: {string.Join(", ", manifest.Parameters.Where(p => !p.Hidden).Select(p => "--" + p.Option))}.");
            var given = value ?? (p.Type == ParameterType.Bool ? "true"
                : throw new UsageException($"--{option} needs a value{(p.Choices.Count > 0 ? ": " + string.Join(", ", p.Choices) : "")}."));
            // A list setting is given once per value (--parameter Title:string --parameter Count:int), held one per line;
            // so are crud's words for each model (--route Deal=sales/deals --route Contact=people).
            var joined = p.Type == ParameterType.List || manifest.Id == "crud" && p.Name is "Name" or "Route" or "Singular" or "Plural";
            settings[p.Name] = joined && settings.TryGetValue(p.Name, out var earlier) ? earlier + "\n" + given : given;
        }
        return settings;
    }

    // The project: --project (a folder or .csproj), else the nearest folder up from here with one .csproj, or
    // with a solution whose one web project is it. Either project of an app with a .Client project will do.
    string FindProject(string? given)
    {
        if (given is not null)
        {
            var full = Path.GetFullPath(given, workingDirectory);
            if (full.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && File.Exists(full)) return full;
            if (!Directory.Exists(full)) throw new UsageException($"No project at {given}.");
            return OneProject(full) ?? throw new UsageException($"No .csproj file in {given}.");
        }
        for (var dir = new DirectoryInfo(workingDirectory); dir is not null; dir = dir.Parent)
            if (OneProject(dir.FullName) is { } csproj) return csproj;
        throw new UsageException(NoProjectHere);
    }

    const string NoProjectHere = "No .csproj file here or in a folder above. Run izzy in your project, or give --project <path>.";

    string? OneProject(string directory)
    {
        // A path as typed here: from the folder izzy runs in.
        string Here(string path) => Path.GetRelativePath(workingDirectory, path).Replace('\\', '/');
        var projects = Directory.GetFiles(directory, "*.csproj");
        if (projects.Length > 1)
            throw new UsageException($"More than one .csproj file in {directory} ({string.Join(", ", projects.Select(Path.GetFileName).Order(StringComparer.Ordinal))}). Give the app's .csproj with --project, such as --project {Here(projects.Order(StringComparer.Ordinal).First())}.");
        if (projects.Length == 1) return projects[0];
        // A solution folder: the web project it lists (MyApp, not MyApp.Client).
        var solutions = Directory.GetFiles(directory, "*.sln").Concat(Directory.GetFiles(directory, "*.slnx")).ToList();
        // A .sln and its .slnx side by side: izzy can't tell which is the app's.
        if (solutions.Count > 1)
            throw new UsageException($"More than one solution file in {directory} ({string.Join(", ", solutions.Select(Path.GetFileName).Order(StringComparer.Ordinal))}). Give the app's .csproj with --project <path>.");
        if (solutions.Count != 1) return null;
        var web = Regex.Matches(File.ReadAllText(solutions[0]), @"[\w.\-\\/ ]+\.csproj")
            .Select(m => Path.GetFullPath(Path.Combine(directory, m.Value.Trim().Replace('\\', Path.DirectorySeparatorChar))))
            .Where(File.Exists).Distinct()
            .Where(p => File.ReadAllText(p).Contains("Sdk=\"Microsoft.NET.Sdk.Web\"", StringComparison.OrdinalIgnoreCase))
            .ToList();
        // Two web projects (the app and an API): the one with a .Client project, else ask.
        if (web.Count > 1 && web.Where(p => Regex.IsMatch(File.ReadAllText(p), @"ProjectReference\s+Include=""[^""]*\.Client\.csproj""", RegexOptions.IgnoreCase)).ToList() is [var app]) return app;
        if (web.Count > 1)
            throw new UsageException($"{Path.GetFileName(solutions[0])} has more than one web project ({string.Join(", ", web.Select(Path.GetFileNameWithoutExtension))}). Give the app's .csproj with --project, such as --project {Here(web[0])}.");
        return web.Count == 1 ? web[0] : null;
    }

    // --at <file>:<line>, the file relative to here (or absolute, as an editor gives it), inside the project.
    Placement? Placement(string? at, ProjectInfo project)
    {
        if (at is null) return null;
        var colon = at.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(at[(colon + 1)..], out var line) || line < 1)
            throw new UsageException($"--at is <file>:<line>, such as Components/Pages/Home.razor:12, not \"{at}\".");
        return new Placement(InProject(at[..colon], project), line);
    }

    // A file given on the command line, by its path from the app's folder: from here (or absolute) when the project has
    // it there, else from the project's own folder (--project app --at Components/Pages/Home.razor:5 from the folder above).
    string InProject(string file, ProjectInfo project)
    {
        string? Try(string from)
        {
            try { return project.Relative(Path.GetFullPath(file, from)); }
            catch (GenerationException) { return null; }
        }
        var here = Try(workingDirectory);
        if (here is not null && project.ReadFile(here) is not null) return here;
        if (!Path.IsPathRooted(file) && project.Directory is { } root)
            foreach (var folder in new[] { project.Host, "", project.Client }.OfType<string>().Distinct())
                if (Try(Path.Combine(root, folder)) is { } there && project.ReadFile(there) is not null) return there;
        return here ?? throw new UsageException($"{file} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
    }

    static bool ReferencesIzzyBlazor(string csproj) =>
        Regex.IsMatch(csproj, """PackageReference\s+Include="IzzyBlazor(\.Core)?"|ProjectReference\s+Include="[^"]*IzzyBlazor(\.Core)?\.csproj" """.TrimEnd(), RegexOptions.IgnoreCase);

    static string? ReadFile(string root, string path)
    {
        var full = Path.GetFullPath(Path.Combine(root, path));
        if (!ProjectInfo.Inside(Path.GetFullPath(root), full)) throw new GenerationException($"{path} is outside the project.");
        return File.Exists(full) ? File.ReadAllText(full) : null;
    }

    // An item's settings as JSON: a list setting (--parameter, given once per value) as an array of its values.
    static JsonObject SettingsJson(IReadOnlyDictionary<string, string> settings, IEnumerable<string> names, ItemManifest? item) =>
        new(names.Select(name => KeyValuePair.Create(name, item?.Parameters.FirstOrDefault(p => p.Name == name) is { Type: ParameterType.List }
            ? (JsonNode?)new JsonArray(settings[name].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(v => (JsonNode)v).ToArray())
            : settings[name])));

    /// <summary>
    /// The changeset as a diff, its settings files (appsettings*.json) old and new with their passwords and client
    /// secrets as ********: a diff goes to a terminal, a log or an agent.
    /// </summary>
    static string MaskedDiff(Changeset changes, ProjectInfo project)
    {
        static bool IsSettings(string path) => Path.GetFileName(path) is var n && n.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (!changes.Creates.Any(c => IsSettings(c.Path)) && !changes.Inserts.Any(i => IsSettings(i.Path))) return ChangesetWriter.Diff(changes, project);
        var masked = project with { ReadFile = p => project.ReadFile(p) is { } t && IsSettings(p) ? Database.MaskedSettings(t) : project.ReadFile(p) };
        var inserts = new List<TextInsert>();
        foreach (var group in changes.Inserts.GroupBy(i => i.Path))
        {
            if (!IsSettings(group.Key)) { inserts.AddRange(group); continue; }
            var original = project.ReadFile(group.Key) ?? "";
            inserts.Add(AppSettings.Replace(group.Key, Database.MaskedSettings(original), Database.MaskedSettings(ChangesetWriter.Merge(original, group))));
        }
        return ChangesetWriter.Diff(new Changeset
        {
            Creates = [.. changes.Creates.Select(c => IsSettings(c.Path) && c.Text is not null ? c with { Text = Database.MaskedSettings(c.Text) } : c)],
            Inserts = inserts, Packages = changes.Packages, Conflicts = changes.Conflicts, Warnings = changes.Warnings,
        }, masked);
    }

    static JsonObject ChangesetJson(Changeset c, bool written, ItemManifest? item = null) => new()
    {
        ["written"] = written,
        ["creates"] = new JsonArray(c.Creates.Select(f => (JsonNode)(f.Text is not null
            ? new JsonObject { ["path"] = f.Path, ["text"] = f.Text }
            : new JsonObject { ["path"] = f.Path, ["base64"] = Convert.ToBase64String(f.Bytes!) })).ToArray()),
        ["inserts"] = new JsonArray(c.Inserts.Select(i => (JsonNode)new JsonObject
        {
            ["path"] = i.Path, ["offset"] = i.Offset, ["length"] = i.Length, ["text"] = i.Text, ["originalHash"] = i.OriginalHash,
        }).ToArray()),
        ["deletes"] = new JsonArray(c.Deletes.Select(p => (JsonNode)p).ToArray()),
        ["packages"] = new JsonArray(c.Packages.Select(p => (JsonNode)new JsonObject { ["id"] = p.Id, ["version"] = p.Version }).ToArray()),
        ["conflicts"] = new JsonArray(c.Conflicts.Select(p => (JsonNode)p).ToArray()),
        ["warnings"] = new JsonArray(c.Warnings.Select(w => (JsonNode)w).ToArray()),
        ["warningsDetail"] = WarningDetails.Of(c.Warnings),
        ["settings"] = SettingsJson(c.Settings, c.Settings.Keys, item),
        ["generated"] = SettingsJson(c.Settings, c.Generated, item),
        ["hash"] = c.Hash(),
    };

    static JsonObject ProChoices(ItemManifest m) =>
        new(m.Parameters.Where(p => p.ProChoices.Count > 0)
            .Select(p => KeyValuePair.Create(p.Name, (JsonNode?)new JsonArray(p.ProChoices.Select(c => (JsonNode)c).ToArray()))));

    void Print(JsonNode node) => _data.Write(node.ToJsonString(Json).ReplaceLineEndings("\n") + "\n");

    static string Lower<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}

/// <summary>The changes aren't the ones a preview showed (<c>--expect</c>): nothing was written.</summary>
sealed class PreviewChangedException() : Exception("These aren't the changes that were previewed, so nothing was written: a file they change has changed since. Preview them again.");
