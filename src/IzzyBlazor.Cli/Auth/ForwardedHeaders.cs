using System.Net;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy auth set --forwarded-headers [--proxy <address or network>]...: the proxy's headers read in Program.cs.
static partial class Auth
{
    /// <summary>
    /// The lines before builder.Build() that read a proxy's X-Forwarded-For and X-Forwarded-Proto. With no proxies
    /// named, both lists are cleared (a hosted proxy such as Fly's or Cloudflare's has no fixed address, as Microsoft's
    /// proxy guidance allows when the app is reachable only through the proxy); with proxies, only those are trusted,
    /// as that guidance recommends.
    /// </summary>
    public static string[] ForwardedHeaderLines(IReadOnlyList<string> proxies) =>
    [
        "// Behind a proxy (Fly, Cloudflare, a load balancer) the app sees the proxy's request, not the browser's: it",
        "// takes the scheme and address from X-Forwarded-Proto and X-Forwarded-For, so the login's redirect URIs stay https.",
        .. proxies.Count == 0
            ? new[] { "// The lists are cleared because such a proxy isn't on this machine: keep the app reachable through the proxy alone." }
            : ["// Only the proxy's addresses are trusted to set them."],
        "builder.Services.Configure<ForwardedHeadersOptions>(options =>",
        "{",
        "    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;",
        .. TrustLines(proxies).Select(l => "    " + l),
        "});",
    ];

    // options.KnownIPNetworks.Clear(), or the proxies named, each an address or a network (10.0.0.0/8).
    static IEnumerable<string> TrustLines(IReadOnlyList<string> proxies) =>
        proxies.Count == 0
            ? ["options.KnownIPNetworks.Clear();", "options.KnownProxies.Clear();"]
            : proxies.Select(p => p.Contains('/')
                ? $"options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(\"{p}\"));"
                : $"options.KnownProxies.Add(System.Net.IPAddress.Parse(\"{p}\"));");

    /// <summary>Checks each proxy is an address (10.0.0.5) or a network (10.0.0.0/8), as the app will parse it.</summary>
    public static IReadOnlyList<string> Proxies(IEnumerable<string> given)
    {
        var proxies = new List<string>();
        foreach (var raw in given)
        {
            var p = raw.Trim();
            var ok = p.Contains('/') ? System.Net.IPNetwork.TryParse(p, out _) : IPAddress.TryParse(p, out _);
            if (!ok) throw new UsageException($"--proxy {p} isn't an IP address (10.0.0.5) or a network (10.0.0.0/8).");
            proxies.Add(p);
        }
        return proxies;
    }

    /// <summary>
    /// Program.cs reading the proxy's headers, with authentication after them: the fix for the forwarded-headers
    /// warning. With <paramref name="proxies"/> on an app that clears the lists, the lists become those proxies.
    /// </summary>
    public static Changeset SetForwardedHeaders(State state, IReadOnlyList<string> proxies)
    {
        var program = state.Program;
        var warnings = new List<string>();
        if (!program.Contains("UseForwardedHeaders(", StringComparison.Ordinal))
        {
            program = Code.BeforeBuild(program, ForwardedHeaderLines(proxies), state.ProgramCs);
            program = Code.AfterBuild(program, "app.UseForwardedHeaders();");
            program = Code.Usings(program, ["Microsoft.AspNetCore.HttpOverrides"]);
        }
        else if (proxies.Count > 0)
        {
            var cleared = Regex.Match(program, @"^(?<i>[ \t]*)options\.KnownIPNetworks\.Clear\(\);[^\r\n]*\r?\n[ \t]*options\.KnownProxies\.Clear\(\);[^\r\n]*(?<nl>\r?\n)", RegexOptions.Multiline);
            if (cleared.Success)
            {
                var indent = cleared.Groups["i"].Value;
                var nl = cleared.Groups["nl"].Value;
                program = program.Remove(cleared.Index, cleared.Length).Insert(cleared.Index, string.Concat(TrustLines(proxies).Select(l => indent + l + nl)));
                program = program.Replace("// The lists are cleared because such a proxy isn't on this machine: keep the app reachable through the proxy alone.",
                    "// Only the proxy's addresses are trusted to set them.", StringComparison.Ordinal);
            }
            else warnings.Add($"{state.ProgramCs} configures ForwardedHeadersOptions its own way, so izzy left it: add the proxies to KnownProxies or KnownIPNetworks there.");
        }
        if (!program.Contains("UseAuthentication(", StringComparison.Ordinal))
            program = Code.AfterForwardedHeaders(program,
            [
                "// Authentication runs after the forwarded headers, so the login sees the browser's https scheme.",
                "app.UseAuthentication();",
                .. program.Contains("UseAuthorization(", StringComparison.Ordinal) ? Array.Empty<string>() : ["app.UseAuthorization();"],
            ]) ?? program;
        var inserts = program == state.Program ? new List<TextInsert>() : [AppSettings.Replace(state.ProgramCs, state.Program, program)];
        return new Changeset { Creates = [], Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings };
    }
}
