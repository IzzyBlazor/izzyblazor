namespace IzzyBlazor.Cli;

// The dotnet ef lines izzy prints, as they run from the folder izzy ran in.
static partial class Database
{
    /// <summary>
    /// <c>dotnet ef</c> and <paramref name="command"/> (database update, migrations add Users), with --project when
    /// the server project is in a folder of its own (an Auto or WebAssembly app's, run from the solution's folder),
    /// and --context <paramref name="context"/> when the app has more than one DbContext (<paramref name="several"/>,
    /// else the server project's DbContext classes say).
    /// </summary>
    public static string Ef(ProjectInfo project, string command, string? context = null, bool? several = null)
    {
        var line = "dotnet ef " + command;
        if (project.Host.Length > 0) line += " --project " + project.Host.TrimEnd('/');
        if (context is not null && (several ?? ContextClasses(ServerFiles(project)).Count > 1)) line += " --context " + context;
        return line;

        // The server project's .cs files, on disk or in an app izzy new is making.
        static List<(string Path, string Text)> ServerFiles(ProjectInfo project) =>
            [.. Crud.SourceFiles(project).Where(s => s.Path.StartsWith(project.Host, StringComparison.Ordinal)
                && (project.Client is null || !s.Path.StartsWith(project.Client, StringComparison.Ordinal)))];
    }
}
