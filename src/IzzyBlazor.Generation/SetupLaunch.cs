using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace IzzyBlazor.Generation;

public static partial class Setup
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// What izzy init adds so F5 runs the app in VS Code without C# Dev Kit (the C# extension alone, Cursor,
    /// VSCodium), as a new app has it: <c>.vscode/launch.json</c>, which starts the server project with its
    /// launchSettings.json profile, and the <c>build</c> task it runs first. Nothing when the app has a
    /// launch.json of its own; a tasks.json of the app's gets the build task added when it has none.
    /// </summary>
    public static (IReadOnlyList<FileCreate> Creates, IReadOnlyList<TextInsert> Inserts, IReadOnlyList<string> Warnings) LaunchFiles(ProjectInfo project)
    {
        if (project.ReadFile(".vscode/launch.json") is not null) return ([], [], []);
        var folder = "${workspaceFolder}" + (project.Host.Length > 0 ? "/" + project.Host.TrimEnd('/') : "");
        var csproj = project.ReadFile(project.Host + project.Name + ".csproj");
        XDocument? xml = null;
        try { xml = csproj is null ? null : XDocument.Parse(csproj); }
        catch (System.Xml.XmlException e)
        {
            return ([], [], [$"{project.Host}{project.Name}.csproj isn't XML izzy can read ({e.Message}), so .vscode/launch.json and tasks.json weren't added."]);
        }
        string? Property(string name) => xml?.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
        var assembly = Property("AssemblyName") is { Length: > 0 } named && !named.Contains("$(", StringComparison.Ordinal) ? named : project.Name;
        // A framework set in Directory.Build.props or by a property isn't known here: .NET 10, which init needs.
        var framework = (Property("TargetFramework") ?? Property("TargetFrameworks"))?.Split(';')[0].Trim() is { } tfm && Regex.IsMatch(tfm, @"^net\d+\.\d+$") ? tfm : "net10.0";

        var configuration = new JsonObject
        {
            ["name"] = project.Name,
            ["type"] = "coreclr",
            ["request"] = "launch",
            ["preLaunchTask"] = "build",
            ["program"] = $"{folder}/bin/Debug/{framework}/{assembly}.dll",
            ["cwd"] = folder,
        };
        if (LaunchProfile(project) is { } profile) configuration["launchSettingsProfile"] = profile;
        else configuration["env"] = new JsonObject { ["ASPNETCORE_ENVIRONMENT"] = "Development" };
        configuration["serverReadyAction"] = new JsonObject { ["action"] = "openExternally", ["pattern"] = @"\bNow listening on:\s+(https?://\S+)" };
        var launch = new JsonObject { ["version"] = "0.2.0", ["configurations"] = new JsonArray(configuration) };
        List<FileCreate> creates = [new(".vscode/launch.json", Text(launch), null)];

        var task = new JsonObject
        {
            ["label"] = "build",
            ["type"] = "process",
            ["command"] = "dotnet",
            ["args"] = new JsonArray("build", $"{folder}/{project.Name}.csproj", "/property:GenerateFullPaths=true", "/consoleloggerparameters:NoSummary"),
            ["group"] = "build",
            ["problemMatcher"] = "$msCompile",
        };
        if (project.ReadFile(".vscode/tasks.json") is not { } tasks)
        {
            creates.Add(new(".vscode/tasks.json", Text(new JsonObject { ["version"] = "2.0.0", ["tasks"] = new JsonArray(task) }), null));
            return (creates, [], []);
        }
        // The app's tasks.json, comments and all: a build task of its own is the one F5 runs; else ours goes first in its list.
        if (BuildTask().IsMatch(tasks)) return (creates, [], []);
        if (TasksList().Match(tasks) is not { Success: true } list)
            return (creates, [], [$".vscode/tasks.json has no \"tasks\" list, so F5's build task wasn't added. Add it to the file's tasks: {task.ToJsonString()}"]);
        var newline = tasks.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var empty = tasks.AsSpan(list.Index + list.Length).TrimStart().StartsWith("]");
        var text = string.Join(newline, task.ToJsonString(Indented).ReplaceLineEndings("\n").Split('\n').Select(line => "    " + line));
        var insert = new TextInsert(".vscode/tasks.json", list.Index + list.Length, newline + text + (empty ? newline + "  " : ","), Inserts.Hash(tasks));
        return (creates, [insert], []);
    }

    // The launchSettings.json profile F5 runs: https, as Microsoft's templates name it, else the first that runs the
    // project; null when there's none, and the environment is set in launch.json instead.
    static string? LaunchProfile(ProjectInfo project)
    {
        if (project.ReadFile(project.Host + "Properties/launchSettings.json") is not { } text) return null;
        try
        {
            using var settings = JsonDocument.Parse(text, Lenient);
            if (!settings.RootElement.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Object) return null;
            var runs = profiles.EnumerateObject()
                .Where(p => p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("commandName", out var command) && command.ValueKind == JsonValueKind.String && command.GetString() == "Project")
                .Select(p => p.Name).ToList();
            return runs.Contains("https") ? "https" : runs.FirstOrDefault();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string Text(JsonObject json) => json.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n";

    [GeneratedRegex(@"""label""\s*:\s*""build""")]
    private static partial Regex BuildTask();

    [GeneratedRegex(@"""tasks""\s*:\s*\[")]
    private static partial Regex TasksList();
}
