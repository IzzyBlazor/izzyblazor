using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// Auditing the pages behind a login: izzy audit --login opens a browser for the person to log in however the
// app does it, --login sample logs in as an izzy kit's sample user, and what the browser was given (its cookies
// for the app's site) is kept in .izzy/login.json for the audits after, until the app stops taking it.
static partial class Audit
{
    /// <summary>A login kept for later audits: the site's host, when it was made, who logged in (when izzy knows) and the cookies.</summary>
    public sealed record SignedIn(string Host, string At, string? As, List<JsonObject> Cookies)
    {
        /// <summary>The cookies as names and values, as an audit sends them.</summary>
        public List<KeyValuePair<string, string>> Pairs => [.. Cookies.Select(c => KeyValuePair.Create((string)c["name"]!, (string?)c["value"] ?? ""))];
    }

    /// <summary>Where the logins of an app's audits are kept: beside its other audit files, never in its repository.</summary>
    public static string SignInFile(string home) => Path.Combine(home, ".izzy", "login.json");

    /// <summary>
    /// The kept login for <paramref name="site"/>'s host, without the cookies that have expired since; null when
    /// there is none or none of its cookies is left. A cookie is the host's at every port, as a browser has it, so a
    /// login made with --run is used by the next --run, on its new port.
    /// </summary>
    public static SignedIn? SavedSignIn(string home, Uri site)
    {
        var file = SignInFile(home);
        if (!File.Exists(file)) return null;
        try
        {
            var entry = (JsonNode.Parse(File.ReadAllText(file))?["sites"] as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(s => string.Equals((string?)s["host"], site.Host, StringComparison.OrdinalIgnoreCase));
            if (entry is null) return null;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var cookies = (entry["cookies"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(c => (string?)c["name"] is { Length: > 0 } && ((double?)c["expires"] ?? -1) is var expires && (expires <= 0 || expires > now))
                .Select(c => c.DeepClone().AsObject()).ToList();
            return cookies.Count == 0 ? null : new SignedIn(site.Host, (string?)entry["at"] ?? "", (string?)entry["as"], cookies);
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Keeps <paramref name="signedIn"/>, in place of any earlier one for its host. The file is the owner's alone
    /// where the system has such permissions, and .izzy/.gitignore keeps it out of the repository.
    /// </summary>
    public static void SaveSignIn(string home, SignedIn signedIn)
    {
        var file = SignInFile(home);
        var folder = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(folder);
        JsonArray sites = [];
        try
        {
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["sites"] is JsonArray kept)
                foreach (var site in kept.OfType<JsonObject>().Where(s => !string.Equals((string?)s["host"], signedIn.Host, StringComparison.OrdinalIgnoreCase)))
                    sites.Add(site.DeepClone());
        }
        catch (JsonException) { }
        sites.Add(new JsonObject
        {
            ["host"] = signedIn.Host,
            ["at"] = signedIn.At,
            ["as"] = signedIn.As,
            ["cookies"] = new JsonArray([.. signedIn.Cookies.Select(c => (JsonNode)c.DeepClone())]),
        });
        var text = new JsonObject
        {
            ["about"] = "izzy audit's logins: what the app gave the browser when someone logged in, for the audits after. Keep it to yourself; izzy audit --logout deletes it.",
            ["sites"] = sites,
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        // Made empty and closed to others first, so the cookies are never in a file others can read.
        // On Windows the file takes its folder's permissions: a project under the user's own folder is theirs.
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(file, options))
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(stream.SafeFileHandle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }
        var ignore = Path.Combine(folder, ".gitignore");
        var lines = File.Exists(ignore) ? File.ReadAllLines(ignore) : [];
        if (!lines.Any(l => l.Trim() is "login.json" or "/login.json"))
            File.AppendAllText(ignore, (lines.Length > 0 && !File.ReadAllText(ignore).EndsWith('\n') ? "\n" : "") + "# izzy audit's logins: cookies, never committed.\nlogin.json\n");
    }

    /// <summary>Deletes the kept logins; whether there were any.</summary>
    public static bool SignOut(string home)
    {
        var file = SignInFile(home);
        if (!File.Exists(file)) return false;
        File.Delete(file);
        return true;
    }

    /// <summary>
    /// Opens a browser window at <paramref name="page"/> (or the app's login page, when the page itself doesn't ask
    /// for one) for the person to log in, however the app has them do it; answers with the site's cookies once the
    /// app has given the window a cookie it didn't have on the way in and the page lets that cookie in. The window
    /// is izzy's own, with a profile of its own: the person's browser and its logins are never opened.
    /// </summary>
    public static async Task<List<JsonObject>> SignInByHand(string browserPath, Uri page, Action<string> progress, TimeSpan? patience = null)
    {
        await using var browser = await Chromium.StartAsync(browserPath, visible: true);
        await browser.Send("Page.enable");
        await browser.Send("Network.enable");
        await browser.Send("Page.navigate", new JsonObject { ["url"] = page.ToString() });
        progress("Log in to the app in the browser window izzy opened. The audit starts once you're logged in.");

        // The cookies the window had before it was logged in: those of its first page, and those of every step of
        // the login (its pages, a page with a password field, another site's). Being logged in is a cookie besides these.
        var before = new HashSet<string>(StringComparer.Ordinal);
        var first = true;
        List<JsonObject> jar = [];
        var until = DateTime.UtcNow + (patience ?? TimeSpan.FromMinutes(15));
        while (DateTime.UtcNow < until && !browser.Closed)
        {
            await Task.Delay(500);
            Uri? at;
            bool password;
            try
            {
                var state = JsonNode.Parse((string)(await browser.Evaluate("JSON.stringify({ href: location.href, password: !!document.querySelector('input[type=password]'), ready: document.readyState })"))!)!;
                if ((string?)state["ready"] != "complete" || !Uri.TryCreate((string?)state["href"], UriKind.Absolute, out at)) continue;
                password = (bool?)state["password"] == true;
                // The page's own path and the window's address: a cookie of an app under a path, or of its https address.
                jar = Cookies(await browser.Send("Network.getCookies", new JsonObject { ["urls"] = new JsonArray(page.ToString(), at.ToString()) }));
            }
            // A page between loads has no document to ask, and a window closed meanwhile ends the loop: either way,
            // the next turn decides.
            catch (Exception e) when (e is GenerationException or JsonException or InvalidOperationException) { continue; }

            var mine = SameHost(at, page);
            if (first)
            {
                first = false;
                before.UnionWith(jar.Select(c => (string)c["name"]!));
                // The page let them in without asking: Identity's login page, when the app has one, else the
                // person finds the app's own way in.
                if (mine && at.AbsolutePath.TrimEnd('/') == page.AbsolutePath.TrimEnd('/'))
                {
                    var signIn = new Uri(page, $"/Account/Login?ReturnUrl={Uri.EscapeDataString(page.PathAndQuery)}");
                    if (await HasSignIn(signIn)) await browser.Send("Page.navigate", new JsonObject { ["url"] = signIn.ToString() });
                    else progress("This page didn't ask for a login: go to the app's login page in that window and log in there.");
                }
                continue;
            }
            var onTheWay = !mine || SigningIn(at) || (password && at.AbsolutePath.TrimEnd('/') != page.AbsolutePath.TrimEnd('/'));
            if (onTheWay) before.UnionWith(jar.Select(c => (string)c["name"]!));
            else if (jar.Any(c => !before.Contains((string)c["name"]!)) && await Admitted(page, jar) is In or Denied) return jar;
        }
        throw new GenerationException(browser.Closed
            ? "The browser window closed before you were logged in, so nothing was saved."
            : "Login didn't finish in 15 minutes, so nothing was saved.");
    }

    /// <summary>
    /// Logs in as <paramref name="email"/> on the login page at <paramref name="signIn"/>, in a browser izzy doesn't
    /// show: its form's email and password fields are filled and sent. Answers with the site's cookies once
    /// <paramref name="page"/> lets the account in.
    /// </summary>
    public static async Task<List<JsonObject>> SignInAs(string browserPath, Uri page, Uri signIn, string email, string password)
    {
        await using var browser = await Chromium.StartAsync(browserPath);
        await browser.Send("Page.enable");
        await browser.Send("Network.enable");
        await browser.Send("Page.setLifecycleEventsEnabled", new JsonObject { ["enabled"] = true });
        var origin = new Uri(page.GetLeftPart(UriPartial.Authority));
        var address = new Uri(signIn, $"{signIn.AbsolutePath}?ReturnUrl={Uri.EscapeDataString(page.PathAndQuery)}");
        browser.Drain();
        var navigation = await browser.Send("Page.navigate", new JsonObject { ["url"] = address.ToString() });
        if ((string?)navigation["errorText"] is { Length: > 0 } failed) throw new GenerationException($"izzy couldn't open {address}: {failed}");
        if ((string?)navigation["loaderId"] is { } loader)
            await browser.Event(e => (string?)e["method"] == "Page.lifecycleEvent" && (string?)e["params"]?["name"] == "networkIdle" && (string?)e["params"]?["loaderId"] == loader, TimeSpan.FromSeconds(20));

        var filled = (string?)await browser.Evaluate(Fill.Replace("__EMAIL__", JsonSerializer.Serialize(email)).Replace("__PASSWORD__", JsonSerializer.Serialize(password)));
        if (filled != "sent") throw new GenerationException(filled == "no form"
            ? $"{address} has no form with a password field, so izzy couldn't log in there."
            : $"The login form at {address} has no email field izzy could find.");

        // Sent: the app answers with the page asked for, or the login page again with its error.
        for (var waited = 0; waited < 40; waited++)
        {
            await Task.Delay(500);
            JsonNode state;
            List<JsonObject> jar;
            try
            {
                state = JsonNode.Parse((string)(await browser.Evaluate("JSON.stringify({ href: location.href, password: !!document.querySelector('input[type=password]'), ready: document.readyState, said: [...document.querySelectorAll('[role=alert], .validation-message, .validation-errors')].map(e => e.textContent.trim()).filter(Boolean).join(' ') })"))!)!;
                jar = Cookies(await browser.Send("Network.getCookies", new JsonObject { ["urls"] = new JsonArray(page.ToString(), origin.ToString()) }));
            }
            // A page between loads has no document to ask: the next turn asks again.
            catch (Exception e) when (e is JsonException or InvalidOperationException || e is GenerationException && !browser.Closed) { continue; }
            if ((string?)state["ready"] != "complete" || !Uri.TryCreate((string?)state["href"], UriKind.Absolute, out var at)) continue;
            // Still on the login page, or on one of its steps (a second factor).
            if (at.AbsolutePath.TrimEnd('/').Equals(signIn.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) || SigningIn(at))
            {
                // The form again, with what the app said: after a moment, so it isn't the page as it was sent.
                if ((string?)state["said"] is { Length: > 0 } said && waited > 2)
                    throw new GenerationException($"The login page didn't let {email} in: {said}");
                continue;
            }
            if (jar.Count > 0 && await Admitted(page, jar) is In or Denied) return jar;
            throw new GenerationException($"izzy logged in as {email}, and {page.PathAndQuery} still asks for a login.");
        }
        throw new GenerationException($"The login page didn't let {email} in within 20 seconds.");
    }

    // The login form: the form with a password field, its email or user name field, both filled and the form sent
    // as its button would send it (an enhanced form's script takes it from there).
    const string Fill = """
        (() => {
          const field = document.querySelector("input[type=password]");
          const form = field && field.form;
          if (!form) return "no form";
          const email = form.querySelector("input[type=email]") || form.querySelector("input[autocomplete~=username]")
            || [...form.querySelectorAll("input")].find(i => /email|user/i.test(i.name || i.id || ""));
          if (!email) return "no email";
          const set = (input, value) => {
            input.value = value;
            input.dispatchEvent(new Event("input", { bubbles: true }));
            input.dispatchEvent(new Event("change", { bubbles: true }));
          };
          set(email, __EMAIL__);
          set(field, __PASSWORD__);
          form.requestSubmit();
          return "sent";
        })()
        """;

    // Identity's steps between the login page and the app: two-factor, a recovery code, an outside provider's return.
    static bool SigningIn(Uri at) =>
        at.AbsolutePath.Contains("/Account/Login", StringComparison.OrdinalIgnoreCase) || at.AbsolutePath.Contains("/Account/ExternalLogin", StringComparison.OrdinalIgnoreCase)
        || at.AbsolutePath.StartsWith("/signin-", StringComparison.OrdinalIgnoreCase);

    // The browser's cookies as kept: what sending them again needs, and when each ends.
    static List<JsonObject> Cookies(JsonNode answer) =>
        [.. (answer["cookies"] as JsonArray ?? []).OfType<JsonObject>().Select(c => new JsonObject
        {
            ["name"] = (string?)c["name"], ["value"] = (string?)c["value"], ["domain"] = (string?)c["domain"], ["path"] = (string?)c["path"],
            ["expires"] = (double?)c["expires"] ?? -1, ["httpOnly"] = (bool?)c["httpOnly"] ?? false, ["secure"] = (bool?)c["secure"] ?? false,
        })];

    /// <summary>What a page answers a request with: itself or another page of the app (in), a login, or a page the account may not open.</summary>
    public const string In = "in", Out = "sign-in", Denied = "denied", Unknown = "unknown";

    /// <summary>
    /// What <paramref name="page"/> answers when asked for with <paramref name="cookies"/>, its redirects followed
    /// (the cookies go only to its host): <see cref="In"/>, <see cref="Out"/>, <see cref="Denied"/>, or
    /// <see cref="Unknown"/> when it couldn't be asked.
    /// </summary>
    public static async Task<string> Admitted(Uri page, IReadOnlyList<JsonObject> cookies)
    {
        var header = string.Join("; ", cookies.Select(c => $"{(string)c["name"]!}={(string?)c["value"]}"));
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("izzy-audit");
        var address = page;
        try
        {
            for (var hops = 0; hops < 10; hops++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                if (header.Length > 0 && SameHost(address, page)) request.Headers.Add("Cookie", header);
                using var response = await client.SendAsync(request);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } to)
                {
                    address = new Uri(address, to);
                    if (!SameHost(address, page)) return Shut(page, address, false, false) ?? In;
                    continue;
                }
                if ((int)response.StatusCode is 401) return Out;
                if ((int)response.StatusCode is 403) return Denied;
                // The page itself, whatever it holds; a page it led to, unless that is a login.
                if (address == page) return In;
                var html = response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : "";
                return Shut(page, address, PasswordField().IsMatch(html), EmailField().IsMatch(html)) ?? In;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException) { }
        return Unknown;
    }

    /// <summary>
    /// What the app answers <paramref name="page"/> asked for with the preview's <paramref name="headers"/>: whether it
    /// answered at all, its reason when it refused them with a 400 (a stale token, a persona it doesn't know), and
    /// whether the answer says it was made as the persona (X-Izzy-Preview).
    /// </summary>
    public static async Task<(bool Answered, string? Refused, bool Confirmed)> PreviewAnswer(Uri page, IReadOnlyDictionary<string, string> headers)
    {
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("izzy-audit");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, page);
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
            request.Headers.Accept.ParseAdd("text/html");
            using var response = await client.SendAsync(request);
            if ((int)response.StatusCode != 400) return (true, null, response.Headers.Contains(AppPreview.ConfirmHeader));
            var said = (await response.Content.ReadAsStringAsync()).Trim();
            return (true, said.Length is > 0 and < 400 && !said.Contains('<', StringComparison.Ordinal) ? said : "it answered 400 Bad Request.", false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException) { return (false, null, false); }
    }

    // Whether the app has a login page there: it answers, on its own host, with a password field.
    static async Task<bool> HasSignIn(Uri address)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        try
        {
            using var response = await client.GetAsync(address);
            return response.IsSuccessStatusCode && PasswordField().IsMatch(await response.Content.ReadAsStringAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    // One host, whatever the scheme and port: a cookie is the host's, as a browser keeps it.
    static bool SameHost(Uri a, Uri b) => string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The sample user of the kit or starter this app was made from, as <c>.izzy/items.json</c> records it (in the
    /// app's folder or one of the two above it), with its settings read from the app's appsettings; null when none of
    /// the app's items has one.
    /// </summary>
    public static (string Name, string Email, string Password, string SignIn)? SampleUser(string app, Func<string, ItemManifest?> manifest)
    {
        var folder = new DirectoryInfo(app);
        for (var up = 0; folder is not null && up < 3; folder = folder.Parent, up++)
        {
            var record = Path.Combine(folder.FullName, ".izzy", "items.json");
            if (File.Exists(record))
            {
                JsonArray? items = null;
                try { items = JsonNode.Parse(File.ReadAllText(record))?["items"] as JsonArray; }
                catch (JsonException) { }
                foreach (var id in (items ?? []).Select(i => (string?)i?["id"]).OfType<string>().Distinct())
                    if (manifest(id)?.SampleUser is { } user)
                        return (user.Name, Setting(app, user.Email), Setting(app, user.Password), user.SignIn);
            }
            if (Directory.Exists(Path.Combine(folder.FullName, ".git")) || File.Exists(Path.Combine(folder.FullName, ".git"))) break;
        }
        return null;
    }

    // "jamie@{Seed:Domain}" with the app's Seed:Domain: from appsettings.Development.json, then appsettings.json.
    static string Setting(string app, string text) => SettingName().Replace(text, m =>
    {
        foreach (var name in new[] { "appsettings.Development.json", "appsettings.json" })
        {
            var file = Path.Combine(app, name);
            if (!File.Exists(file)) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
            catch (JsonException) { continue; }
            foreach (var part in m.Groups[1].Value.Split(':')) node = node is JsonObject o ? o.FirstOrDefault(p => string.Equals(p.Key, part, StringComparison.OrdinalIgnoreCase)).Value : null;
            if (node is JsonValue value && value.ToString() is { Length: > 0 } found) return found;
        }
        throw new UsageException($"The sample user's {m.Groups[1].Value} isn't in the app's appsettings.Development.json, so izzy can't log in as them. Log in yourself with --login.");
    });

    [GeneratedRegex(@"\{([A-Za-z0-9_.:-]+)\}")]
    private static partial Regex SettingName();

    [GeneratedRegex("""<input\b[^>]*\btype\s*=\s*["']?password\b""", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordField();

    [GeneratedRegex("""<input\b[^>]*\b(?:type\s*=\s*["']?email\b|autocomplete\s*=\s*["'][^"']*\busername\b)""", RegexOptions.IgnoreCase)]
    private static partial Regex EmailField();
}
