namespace IzzyBlazor.Cli;

// The dotnet ef lines izzy prints, as they run from the folder izzy ran in.
static partial class Database
{
    /// <summary>
    /// The folder izzy runs in, which the printed dotnet ef lines run from; null outside a command (a test calling
    /// a generator), when the lines are from the app's folder.
    /// </summary>
    public static readonly AsyncLocal<string?> RunFrom = new();

    /// <summary>
    /// <c>dotnet ef</c> and <paramref name="command"/> (database update, migrations add Users), with --project when
    /// the server project isn't the folder izzy ran in (an Auto or WebAssembly app's, run from the solution's
    /// folder; any app given with --project from elsewhere), and --context <paramref name="context"/> when the app
    /// has more than one DbContext (<paramref name="several"/>, else the server project's DbContext classes say).
    /// </summary>
    public static string Ef(ProjectInfo project, string command, string? context = null, bool? several = null)
    {
        var line = "dotnet ef " + command;
        if (ProjectFolder(project) is { Length: > 0 } folder) line += " --project " + (folder.Contains(' ') ? $"\"{folder}\"" : folder);
        if (context is not null && (several ?? ContextClasses(ServerFiles(project)).Count > 1)) line += " --context " + context;
        return line;

        // The server project's .cs files, on disk or in an app izzy new is making.
        static List<(string Path, string Text)> ServerFiles(ProjectInfo project) =>
            [.. Crud.SourceFiles(project).Where(s => s.Path.StartsWith(project.Host, StringComparison.Ordinal)
                && (project.Client is null || !s.Path.StartsWith(project.Client, StringComparison.Ordinal)))];
    }

    /// <summary>
    /// The line that applies the app's migrations: <c>izzy database update</c> (no dotnet-ef tool needed), with
    /// --project when izzy ran outside the app; or, when the app has more than one DbContext and the line is for
    /// one of them, dotnet ef's, which takes --context (izzy database update picks the context by connection).
    /// </summary>
    public static string Update(ProjectInfo project, string? context = null, bool? several = null)
    {
        if (context is not null && (several ?? ContextClasses(Crud.SourceFiles(project).Where(s => s.Path.StartsWith(project.Host, StringComparison.Ordinal)
                && (project.Client is null || !s.Path.StartsWith(project.Client, StringComparison.Ordinal))).ToList()).Count > 1))
            return Ef(project, "database update", context, true);
        var line = "izzy database update";
        if (RunFrom.Value is { } from && project.Directory is { } app && project.ListFiles is null
            && Path.GetRelativePath(Path.GetFullPath(from), Path.GetFullPath(app)).Replace('\\', '/').TrimEnd('/') is var relative and not "." and not "")
            line += " --project " + (relative.Contains(' ') ? $"\"{relative}\"" : relative);
        return line;
    }

    // The server project's folder from where the line runs: from the folder izzy ran in, or from the app's folder
    // for an app izzy new is making (its notes say "in the app's folder"); empty when it's that folder.
    static string ProjectFolder(ProjectInfo project)
    {
        if (RunFrom.Value is not { } from || project.Directory is null || project.ListFiles is not null) return project.Host.TrimEnd('/');
        var server = Path.GetFullPath(Path.Combine(project.Directory, project.Host));
        var relative = Path.GetRelativePath(Path.GetFullPath(from), server).Replace('\\', '/').TrimEnd('/');
        return relative == "." ? "" : relative;
    }
}
