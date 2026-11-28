using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>A package an IzzyBlazor release needs at a version or newer, and why.</summary>
sealed record RequiredPackage(string Id, string Version, string Reason);

/// <summary>What one IzzyBlazor release needs of an app: its target framework and the packages it needs at least.</summary>
/// <param name="Release">The release that set these; later releases that list nothing keep them.</param>
sealed record Requirement(string Release, string Framework, string Reason, IReadOnlyList<RequiredPackage> Packages)
{
    /// <summary>The framework's .NET version: 10 for net10.0.</summary>
    public int Major => UpgradePlan.Major(Framework) ?? 0;

    /// <summary>
    /// What <paramref name="version"/> needs, from the record (requirements.json: beside izzy, and in each
    /// IzzyBlazor.Core package under tools/izzy): the newest entry at or before it. Null when the record has none.
    /// </summary>
    public static Requirement? For(string json, string version)
    {
        var releases = JsonNode.Parse(json)?["releases"]?.AsArray() ?? [];
        return releases.Select(r => new Requirement((string)r!["version"]!, (string)r["framework"]!, (string)r["reason"]!,
                (r["packages"]?.AsArray() ?? []).Select(p => new RequiredPackage((string)p!["id"]!, (string)p["version"]!, (string)p["reason"]!)).ToList()))
            .Where(r => Releases.Compare(r.Release, version) <= 0)
            .OrderBy(r => r.Release, Comparer<string>.Create(Releases.Compare)).LastOrDefault();
    }
}

/// <summary>Something the person must change for the move, which izzy doesn't: where it is and what to do.</summary>
sealed record PlanFinding(string Kind, string? Path, int? Line, string Message)
{
    public JsonObject Json() => new() { ["kind"] = Kind, ["path"] = Path, ["line"] = Line, ["message"] = Message };
}

/// <summary>
/// izzy upgrade --plan: what moving an app to another IzzyBlazor release takes, before it moves. It reads the app's
/// project files, global.json, Dockerfiles and CI files, and restores a copy of the projects at the new versions
/// to hear what NuGet says. It writes nothing in the app.
/// </summary>
static partial class UpgradePlan
{
    /// <summary>A place in a file that sets a version or a framework, and what it sets.</summary>
    public sealed record Place(string Path, int Line, string Value)
    {
        public JsonObject Json() => new() { ["path"] = Path, ["line"] = Line, ["value"] = Value };
    }

    /// <summary>The .NET version of a framework name: 10 for net10.0 and net10.0-browser; null for netstandard2.1 and the like.</summary>
    public static int? Major(string framework) =>
        FrameworkName().Match(framework.Trim()) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>
    /// The target frameworks of the projects that reference IzzyBlazor, from each project, else from the
    /// Directory.Build.props above it. A framework set by an MSBuild property is listed as it's written.
    /// </summary>
    public static List<Place> Frameworks(string root, IEnumerable<string> projects)
    {
        var places = new List<Place>();
        foreach (var project in projects)
        {
            // The project first, then each Directory.Build.props from its folder up to the app's.
            var candidates = new List<string> { project };
            for (var folder = Parent(project); ; folder = Parent(folder))
            {
                candidates.Add(Join(folder, "Directory.Build.props"));
                if (folder.Length == 0) break;
            }
            foreach (var candidate in candidates)
            {
                if (!File.Exists(Path.Combine(root, candidate))) continue;
                var text = Uncommented(File.ReadAllText(Path.Combine(root, candidate)));
                var set = TargetFramework().Matches(text);
                if (set.Count == 0) continue;
                places.AddRange(set.Select(m => new Place(candidate, LineOf(text, m.Groups[1].Index), m.Groups[1].Value.Trim())));
                break;
            }
        }
        return places.DistinctBy(p => (p.Path, p.Line)).ToList();
    }

    static string Parent(string path) => Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "";

    static string Join(string folder, string name) => folder.Length == 0 ? name : $"{folder}/{name}";

    /// <summary>The packages the app references with a version of its own (PackageReference, or PackageVersion in Directory.Packages.props).</summary>
    public static List<(string Id, Place At)> References(string root, IEnumerable<string> files)
    {
        var found = new List<(string, Place)>();
        foreach (var path in files)
        {
            var text = Uncommented(File.ReadAllText(Path.Combine(root, path)));
            foreach (var (id, at, length) in Versions(text))
                found.Add((id, new Place(path, LineOf(text, at), text.Substring(at, length))));
        }
        return found;
    }

    // Each package's id and where its version is: Version="…" on the element, or a <Version> element inside it.
    static IEnumerable<(string Id, int At, int Length)> Versions(string text)
    {
        foreach (Match m in Reference().Matches(text))
        {
            if (VersionAttribute().Match(m.Value) is { Success: true } version)
                yield return (m.Groups[1].Value, m.Index + version.Groups[1].Index, version.Groups[1].Length);
            else if (!m.Value.EndsWith("/>", StringComparison.Ordinal) && ChildVersion().Match(text, m.Index + m.Length) is { Success: true } child && child.Index == m.Index + m.Length)
                yield return (m.Groups[1].Value, child.Groups[1].Index, child.Groups[1].Length);
        }
    }

    /// <summary>
    /// A package version as an exact one to compare: 10.0 is 10.0.0. Null for a floating version (10.*), a range or
    /// a property, which can't be compared.
    /// </summary>
    public static string? Exact(string version)
    {
        var parts = version.Trim().Split('-', 2);
        var core = parts[0].Split('.');
        if (core.Length is < 1 or > 3 || core.Any(c => !int.TryParse(c, out _))) return null;
        var full = string.Join('.', core.Concat(Enumerable.Repeat("0", 3 - core.Length)));
        return parts.Length == 2 ? $"{full}-{parts[1]}" : full;
    }

    /// <summary>
    /// What outside the project files pins .NET to an older version than <paramref name="major"/>: the global.json the
    /// SDK finds, Dockerfiles' .NET images, and CI files' .NET versions, from the repository's folder.
    /// </summary>
    public static List<PlanFinding> Pins(string root, int major, string framework)
    {
        var findings = new List<PlanFinding>();
        var repo = RepositoryRoot(root);
        string Relative(string full) => Path.GetRelativePath(root, full).Replace('\\', '/');

        // global.json: the nearest one above the app, as the SDK looks.
        for (var folder = new DirectoryInfo(root); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "global.json");
            if (!File.Exists(path)) continue;
            var text = File.ReadAllText(path);
            if (SdkVersion().Match(text) is { Success: true } sdk && int.TryParse(sdk.Groups[2].Value, out var pinned) && pinned < major)
            {
                var rollForward = RollForward().Match(text) is { Success: true } roll ? roll.Groups[1].Value : null;
                if (rollForward is not ("latestMajor" or "LatestMajor"))
                    findings.Add(new PlanFinding("global.json", Relative(path), LineOf(text, sdk.Index),
                        $"global.json pins the .NET SDK to {sdk.Groups[1].Value}, which can't build {framework}: set its version to a .NET {major} SDK, such as {major}.0.100."));
            }
            break;
        }

        foreach (var path in Files(repo, f => Path.GetFileName(f) is var name && (name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase)
                     || name.EndsWith(".Dockerfile", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Dockerfile.", StringComparison.OrdinalIgnoreCase))))
            foreach (var (line, image, version) in Images(WithArguments(File.ReadAllText(path)), major))
                findings.Add(new PlanFinding("docker", Relative(path), line, $"The Dockerfile builds or runs on {image}:{version}: use {image}:{Moved(version, major)}."));

        foreach (var path in CiFiles(repo))
        {
            var text = File.ReadAllText(path);
            foreach (var (line, version) in CiVersions(text, major))
                findings.Add(new PlanFinding("ci", Relative(path), line, $"The CI file sets up .NET {version}: set it to {major}.0.x."));
            foreach (var (line, image, version) in Images(text, major))
                findings.Add(new PlanFinding("ci", Relative(path), line, $"The CI file runs on {image}:{version}: use {image}:{Moved(version, major)}."));
        }
        return findings;
    }

    // The folder with .git at or above the app's, where Dockerfiles and CI files are; the app's own when none is.
    static string RepositoryRoot(string root)
    {
        for (var folder = new DirectoryInfo(root); folder is not null; folder = folder.Parent)
            if (Directory.Exists(Path.Combine(folder.FullName, ".git")) || File.Exists(Path.Combine(folder.FullName, ".git"))) return folder.FullName;
        return root;
    }

    static IEnumerable<string> Files(string root, Func<string, bool> wanted) =>
        Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true })
            .Where(f => !Path.GetRelativePath(root, f).Replace('\\', '/').Split('/').Any(part => part is "bin" or "obj" or "node_modules" || part.StartsWith('.')))
            .Where(wanted).Order(StringComparer.Ordinal);

    static IEnumerable<string> CiFiles(string repo)
    {
        var workflows = Path.Combine(repo, ".github", "workflows");
        var listed = Directory.Exists(workflows) ? Directory.EnumerateFiles(workflows).Where(f => f.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)) : [];
        var named = new[] { ".gitlab-ci.yml", "bitbucket-pipelines.yml" }.Select(n => Path.Combine(repo, n))
            .Concat(Directory.EnumerateFiles(repo, "azure-pipelines*.y*ml"))
            .Where(File.Exists);
        return listed.Concat(named).Order(StringComparer.Ordinal);
    }

    // An image's tag on the new .NET, its variant kept: 9.0-alpine is 10.0-alpine.
    static string Moved(string tag, int major) => tag.IndexOf('-') is var dash and >= 0 ? $"{major}.0{tag[dash..]}" : $"{major}.0";

    // A Dockerfile with each ARG's default put where it's used (${DOTNET_VERSION}, $DOTNET_VERSION), line by line.
    static string WithArguments(string text)
    {
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (DockerArgument().Match(lines[i]) is { Success: true } argument) { defaults[argument.Groups[1].Value] = argument.Groups[2].Value.Trim('"', '\''); continue; }
            lines[i] = DockerUse().Replace(lines[i], m => defaults.TryGetValue(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var value) ? value : m.Value);
        }
        return string.Join('\n', lines);
    }

    // mcr.microsoft.com/dotnet/sdk:9.0 and the like, older than the major.
    static IEnumerable<(int Line, string Image, string Version)> Images(string text, int major)
    {
        foreach (Match m in DotnetImage().Matches(text))
            if (int.Parse(m.Groups[2].Value) < major) yield return (LineOf(text, m.Index), m.Groups[1].Value, m.Groups[2].Value + m.Groups[3].Value);
    }

    // actions/setup-dotnet's dotnet-version (on its line, or listed under it) and UseDotNet@2's version, older than the major.
    static IEnumerable<(int Line, string Version)> CiVersions(string text, int major)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var key = CiVersionKey().Match(lines[i]);
            if (!key.Success) continue;
            // UseDotNet@2's version is one of its inputs, below the task and before the next one.
            if (key.Groups["key"].Value.Equals("version", StringComparison.OrdinalIgnoreCase)
                && !(Enumerable.Range(0, i).Reverse().Select(k => lines[k]).FirstOrDefault(l => TaskLine().IsMatch(l))?.Contains("UseDotNet@", StringComparison.Ordinal) ?? false)) continue;
            var values = new List<(int, string)>();
            // A value on the key's line, a flow list there ([ '8.0.x', '9.0.x' ]), or a list or block below it.
            var inline = CiVersionValue().Matches(key.Groups["value"].Value);
            if (inline.Count > 0) values.AddRange(inline.Select(v => (i + 1, v.Value)));
            else
            {
                // A list or a block below the key, indented more than it.
                var indent = lines[i].Length - lines[i].TrimStart().Length;
                for (var j = i + 1; j < lines.Length && (lines[j].Trim().Length == 0 || lines[j].Length - lines[j].TrimStart().Length > indent); j++)
                    if (CiVersionValue().Match(lines[j]) is { Success: true } listed) values.Add((j + 1, listed.Value));
            }
            foreach (var (line, value) in values)
                if (int.TryParse(value.Split('.')[0], out var given) && given < major) yield return (line, value);
        }
    }

    /// <summary>
    /// The trial restore: the app's project files copied to a folder of their own, moved to the new versions there,
    /// and restored. Gives what NuGet refused, and what it couldn't check (a feed it couldn't reach). Null when
    /// it ran and nothing was wrong.
    /// </summary>
    public static (List<PlanFinding> NeedsYou, List<PlanFinding> Unchecked) Restore(string root, IReadOnlyList<string> projectFiles,
        Func<string, string, string> move, TimeSpan limit)
    {
        var (needs, unchecked_) = (new List<PlanFinding>(), new List<PlanFinding>());
        var trial = Directory.CreateTempSubdirectory("izzy-plan-").FullName;
        try
        {
            foreach (var path in projectFiles.Concat(Others(root)))
            {
                var target = Path.Combine(trial, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, move(path, File.ReadAllText(Path.Combine(root, path))));
            }
            // A NuGet.config above the app still applies to it: copied in beside the projects.
            if (!Directory.EnumerateFiles(trial).Any(f => Path.GetFileName(f).Equals("nuget.config", StringComparison.OrdinalIgnoreCase))
                && NuGetConfigAbove(root) is { } config)
                File.Copy(config, Path.Combine(trial, "NuGet.config"));
            var projects = projectFiles.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
            File.WriteAllText(Path.Combine(trial, "izzy-plan.slnx"),
                "<Solution>\n" + string.Concat(projects.Select(p => $"  <Project Path=\"{p}\" />\n")) + "</Solution>\n");

            using var process = DotnetHost.Start(trial, ["restore", "izzy-plan.slnx", "--nologo", "-v", "q", "-p:RestoreLockedMode=false", "-p:NuGetAudit=false"],
                "so the trial restore didn't run.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(limit))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                unchecked_.Add(new PlanFinding("restore", null, null, $"The trial restore took longer than {limit.TotalMinutes:0} minutes and was stopped, so whether every package supports the new versions wasn't checked."));
                return (needs, unchecked_);
            }
            // The trial's folder out of the paths, however the system spells it (macOS's /var is /private/var).
            var text = Regex.Replace(stdout.Result + "\n" + stderr.Result, $@"[^\s""'(\[]*{Regex.Escape(Path.GetFileName(trial))}[/\\]?", "");
            var feeds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? unnamed = null;
            foreach (var (path, code, message) in RestoreMessages(text))
            {
                // A feed that can't be reached: once, by its address, however many lines NuGet gives it.
                if (code is "NU1301" or "NU1801" or "NU1302")
                {
                    if (FeedSource().Match(message) is not { Success: true } named) unnamed ??= message;
                    else if (feeds.Add(named.Groups[1].Value.TrimEnd('.')))
                        unchecked_.Add(new PlanFinding("feed", null, null, $"The package feed {named.Groups[1].Value.TrimEnd('.')} couldn't be reached, so the packages on it weren't checked."));
                    continue;
                }
                (bool Unchecked, string Kind, string Text) finding = (code, message) switch
                {
                    ("NU1105", _) => (true, "restore", $"A project outside the app's folder couldn't be restored in the trial, so its packages weren't checked: {message}"),
                    ("NETSDK1045", _) => (false, "sdk", $"This machine's .NET SDK can't build the new framework: {message}"),
                    _ => (false, "restore", message),
                };
                (finding.Unchecked ? unchecked_ : needs).Add(new PlanFinding(finding.Kind, path, null, finding.Text));
            }
            if (unnamed is not null && feeds.Count == 0)
                unchecked_.Add(new PlanFinding("feed", null, null, $"A package feed couldn't be reached, so the packages on it weren't checked: {unnamed}"));
            if (process.ExitCode != 0 && needs.Count == 0 && unchecked_.Count == 0)
                unchecked_.Add(new PlanFinding("restore", null, null, $"The trial restore failed without saying why NuGet refused: {text.Trim().Split('\n').LastOrDefault()?.Trim()}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or IzzyBlazor.Generation.GenerationException)
        {
            unchecked_.Add(new PlanFinding("restore", null, null, $"The trial restore couldn't run ({e.Message}), so whether every package supports the new versions wasn't checked."));
        }
        finally
        {
            try { Directory.Delete(trial, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (needs, unchecked_);
    }

    // What else a restore reads: Directory.Build.targets, NuGet.config, the central versions and the SDK's global.json is left out (the plan checks it apart).
    static IEnumerable<string> Others(string root) =>
        Files(root, f => Path.GetFileName(f) is var name && (name.Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase) || name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase)))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'));

    static string? NuGetConfigAbove(string root)
    {
        for (var folder = new DirectoryInfo(root).Parent; folder is not null; folder = folder.Parent)
            if (folder.EnumerateFiles().FirstOrDefault(f => f.Name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase)) is { } config) return config.FullName;
        return null;
    }

    // NuGet's and MSBuild's errors, once each: "App/App.csproj : error NU1202: Package X is not compatible with net10.0 …".
    // A line NuGet starts with "- " goes on with the one before it ("- Found 32 version(s) in nuget.org …").
    static List<(string? Path, string Code, string Message)> RestoreMessages(string text)
    {
        var messages = new List<(string? Path, string Code, string Message)>();
        foreach (Match m in RestoreLine().Matches(text))
        {
            var path = m.Groups["file"].Value.Trim() is { Length: > 0 } file && !file.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) ? file.Replace('\\', '/') : null;
            var (code, message) = (m.Groups["code"].Value, m.Groups["message"].Value.Trim());
            if (message.StartsWith("- ", StringComparison.Ordinal) && messages.FindLastIndex(x => x.Path == path && x.Code == code) is var last and >= 0)
            {
                if (!messages[last].Message.Contains(message[2..], StringComparison.Ordinal)) messages[last] = messages[last] with { Message = $"{messages[last].Message.TrimEnd('.')}: {message[2..]}" };
                continue;
            }
            if (!messages.Contains((path, code, message))) messages.Add((path, code, message));
        }
        return messages;
    }

    /// <summary>
    /// A project file as the move would leave it, for the trial restore: IzzyBlazor at <paramref name="to"/>, each
    /// framework older than the one needed moved to it, and each package below what's needed raised to that.
    /// </summary>
    public static string Move(string text, string to, Requirement? needs)
    {
        var plain = Uncommented(text);
        var edits = new List<(int At, int Length, string With)>();
        foreach (var (id, at, length) in Versions(plain))
        {
            var given = Exact(plain.Substring(at, length));
            string? with = id.Equals("IzzyBlazor", StringComparison.OrdinalIgnoreCase) || id.Equals("IzzyBlazor.Core", StringComparison.OrdinalIgnoreCase) ? to
                : needs?.Packages.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } needed && given is not null && Releases.Compare(given, needed.Version) < 0 ? needed.Version
                : null;
            if (with is not null) edits.Add((at, length, with));
        }
        if (needs is not null)
            foreach (Match m in TargetFramework().Matches(plain))
            {
                var moved = string.Join(';', m.Groups[1].Value.Split(';').Select(f => Major(f) is { } major && major < needs.Major
                    ? needs.Framework + FrameworkName().Match(f.Trim()).Groups[3].Value : f));
                edits.Add((m.Groups[1].Index, m.Groups[1].Length, moved));
            }
        foreach (var (at, length, with) in edits.OrderByDescending(e => e.At)) text = text[..at] + with + text[(at + length)..];
        return text;
    }

    /// <summary>The text with its XML comments blanked out, the same length, so places in it stay where they were.</summary>
    public static string Uncommented(string text) => XmlComment().Replace(text, m => new string(' ', m.Length));

    public static int LineOf(string text, int offset)
    {
        var line = 1;
        for (var i = 0; i < offset && i < text.Length; i++)
            if (text[i] == '\n') line++;
        return line;
    }

    [GeneratedRegex(@"^net(\d+)\.(\d+)(-[\w.]+)?$")]
    private static partial Regex FrameworkName();

    [GeneratedRegex(@"<TargetFrameworks?>([^<]*)</TargetFrameworks?>", RegexOptions.IgnoreCase)]
    private static partial Regex TargetFramework();

    [GeneratedRegex("""<(?:PackageReference|PackageVersion)\s[^>]*?(?:Include|Update)="([^"]+)"[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex Reference();

    [GeneratedRegex(@"\sVersion=""([^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex VersionAttribute();

    [GeneratedRegex(@"\G\s*<Version>\s*([^<\s]+)\s*</Version>", RegexOptions.IgnoreCase)]
    private static partial Regex ChildVersion();

    [GeneratedRegex(@"""sdk""\s*:\s*\{[^{}]*?""version""\s*:\s*""((\d+)\.[^""]*)""")]
    private static partial Regex SdkVersion();

    [GeneratedRegex(@"""rollForward""\s*:\s*""(\w+)""")]
    private static partial Regex RollForward();

    [GeneratedRegex(@"(mcr\.microsoft\.com/dotnet/(?:core/)?(?:sdk|aspnet|runtime|runtime-deps))(?::|\s*:\s*)(\d+)(\.\d+[\w.-]*)")]
    private static partial Regex DotnetImage();

    [GeneratedRegex(@"^\s*ARG\s+(\w+)=(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex DockerArgument();

    [GeneratedRegex(@"\$\{(\w+)(?::?-[^}]*)?\}|\$(\w+)")]
    private static partial Regex DockerUse();

    // setup-dotnet's dotnet-version, a variable or matrix entry for it (DOTNET_VERSION, dotnet), UseDotNet@2's version.
    [GeneratedRegex(@"^\s*-?\s*(?<key>[\w-]*dotnet[\w-]*version[\w-]*|dotnet|version)\s*:\s*(?<value>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex CiVersionKey();

    // The forms setup-dotnet and UseDotNet@2 take: 8, 8.x, 8.0, 8.0.x, 8.0.100, 8.0.4xx, 9.0.100-preview.1.
    [GeneratedRegex(@"(?<![\w.$])\d+(?:\.(?:x|\d+))?(?:\.(?:x|\d+(?:xx)?(?:-[\w.]+)?))?(?![\w.])")]
    private static partial Regex CiVersionValue();

    // A step that runs a task or an action: where one step's inputs end and the next's begin.
    [GeneratedRegex(@"^\s*-\s*(?:task|uses|script|bash|pwsh|run|name)\s*:")]
    private static partial Regex TaskLine();

    [GeneratedRegex(@"^(?<file>[^\r\n]*?)\s*:\s*(?:error)\s+(?<code>(?:NU|NETSDK|MSB)\d{4})\s*:\s*(?<message>[^\r\n]*?)(?:\s+\[[^\]\r\n]*\])?\r?$", RegexOptions.Multiline)]
    private static partial Regex RestoreLine();

    [GeneratedRegex(@"source (\S+)")]
    private static partial Regex FeedSource();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();
}

/// <summary>
/// Where izzy update, upgrade, check and the plan read an app: the folder of the solution that lists its server
/// project, the projects that solution lists, the Directory.Packages.props and Directory.Build.props above them,
/// and the tool manifest dotnet izzy finds from the server project's folder. With no solution, the app's folder and
/// the project files in it.
/// </summary>
/// <param name="Root">The folder paths are relative to.</param>
/// <param name="VersionFiles">The project files and props that may set IzzyBlazor's version or the framework.</param>
/// <param name="Folders">The projects' folders, from <paramref name="Root"/>: where the app's code is. "" is all of it.</param>
/// <param name="Manifest">The tool manifest, from <paramref name="Root"/>; null when there's none in the solution.</param>
sealed partial record AppLayout(string Root, List<string> VersionFiles, List<string> Folders, string? Manifest)
{
    /// <summary>The manifest's folder from <see cref="Root"/>, ending in a slash ("" for the root's own), as a tool manifest path goes after it.</summary>
    public string ManifestFolder => Manifest is null ? ""
        : Manifest.EndsWith(".config/dotnet-tools.json", StringComparison.OrdinalIgnoreCase) ? Manifest[..^".config/dotnet-tools.json".Length]
        : Manifest[..^"dotnet-tools.json".Length];

    /// <summary>The app's .razor, .cs and .css files, in its projects' folders.</summary>
    public IEnumerable<string> CodeFiles() =>
        ReleaseChanges.Files(Root).Where(p => Folders.Any(f => f.Length == 0 || p.StartsWith(f + "/", StringComparison.Ordinal)));

    public static AppLayout Of(ProjectInfo project)
    {
        var app = project.Directory!;
        var host = Path.GetFullPath(Path.Combine(app, project.Host, project.Name + ".csproj"));
        string root;
        List<string> versionFiles;
        if (Solution(host, app) is { } solution)
        {
            root = solution.Folder;
            var props = new List<string>();
            foreach (var listed in solution.Projects)
                for (var folder = Path.GetDirectoryName(listed)?.Replace('\\', '/') ?? ""; ; folder = Path.GetDirectoryName(folder)?.Replace('\\', '/') ?? "")
                {
                    foreach (var name in new[] { "Directory.Packages.props", "Directory.Build.props" })
                        if ((folder.Length == 0 ? name : $"{folder}/{name}") is var path && File.Exists(Path.Combine(root, path))) props.Add(path);
                    if (folder.Length == 0) break;
                }
            versionFiles = [.. solution.Projects.Concat(props).Distinct().Order(StringComparer.Ordinal)];
        }
        else
        {
            root = app;
            versionFiles = [.. Cli.VersionFiles(root)];
        }
        var folders = versionFiles.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetDirectoryName(p)?.Replace('\\', '/') ?? "").Distinct().ToList();
        if (folders.Count == 0) folders.Add("");
        // dotnet izzy finds the manifest from the folder it runs in: the server project's, then up, within the solution.
        string? manifest = null;
        for (var folder = new DirectoryInfo(Path.GetDirectoryName(host)!); folder is not null && manifest is null; folder = folder.Parent)
        {
            foreach (var name in new[] { ".config/dotnet-tools.json", "dotnet-tools.json" })
                if (manifest is null && File.Exists(Path.Combine(folder.FullName, name))) manifest = Path.GetRelativePath(root, Path.Combine(folder.FullName, name)).Replace('\\', '/');
            if (Path.GetFullPath(folder.FullName).TrimEnd(Path.DirectorySeparatorChar) == Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)) break;
        }
        return new(root, versionFiles, folders, manifest);
    }

    // The solution at the app's folder or one of the two above it (not past a repository's top) that lists the
    // server project, with the projects it lists that exist, from its folder.
    static (string Folder, List<string> Projects)? Solution(string host, string app)
    {
        try
        {
            var folder = new DirectoryInfo(app);
            for (var up = 0; folder is not null && up < 3; folder = folder.Parent, up++)
            {
                foreach (var file in folder.EnumerateFiles("*.sln").Concat(folder.EnumerateFiles("*.slnx")))
                {
                    var listed = ListedProject().Matches(File.ReadAllText(file.FullName))
                        .Select(m => Path.GetFullPath(Path.Combine(folder.FullName, m.Value.Trim().Replace('\\', Path.DirectorySeparatorChar))))
                        .Where(File.Exists).Distinct().ToList();
                    if (listed.Any(p => string.Equals(p, host, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                        return (folder.FullName, listed.Select(p => Path.GetRelativePath(folder.FullName, p).Replace('\\', '/')).ToList());
                }
                // A repository's top: .git is a folder, or a file in a worktree or submodule.
                if (Directory.Exists(Path.Combine(folder.FullName, ".git")) || File.Exists(Path.Combine(folder.FullName, ".git"))) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    [GeneratedRegex(@"[\w.\-\\/ ]+\.csproj")]
    private static partial Regex ListedProject();
}
