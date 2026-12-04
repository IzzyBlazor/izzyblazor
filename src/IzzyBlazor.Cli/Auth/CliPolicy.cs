using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy policy add and izzy set --access.
sealed partial class Cli
{
    // izzy policy add Admin --role Admin
    int AddPolicy(Args args)
    {
        const string usage = "izzy policy add <Name> [--role <Role> ...] [--authenticated] [--claim <type>[=<value>] ...] [--description <text>] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var roles = new List<string>();
        while (args.Take("role") is { } role) roles.AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var claims = new List<(string, string?)>();
        while (args.Take("claim") is { } claim)
        {
            var equals = claim.IndexOf('=');
            claims.Add(equals < 0 ? (claim.Trim(), null) : (claim[..equals].Trim(), claim[(equals + 1)..].Trim()));
        }
        var authenticated = args.Switch("authenticated");
        var description = args.Take("description");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var change = AppPolicies.Add(AppPolicies.Read(project), Auth.Read(project, userSecrets), args.Words[2], roles, authenticated, claims, description);
        var changes = change.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["policy"] = change.Name;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in change.Notes) output.WriteLine(note);
        return 0;
    }

    // izzy set Components/Pages/Reports.razor --access Admin
    int SetPage(Args args)
    {
        const string usage = "izzy set <file> --access Everyone|Authenticated|<Policy> [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var given = args.Take("access") ?? throw new UsageException($"Say who may open the page. Usage: {usage}");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var path = PagePath(project, args.Words[2]);
        var page = project.ReadFile(path) ?? throw new UsageException($"{path} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
        var state = AppPolicies.Read(project);
        var access = AppPolicies.Parse(given, state, Crud.SignsIn(project.ReadFile(project.Host + "Program.cs") ?? ""));
        var changes = AppPolicies.SetPage(path, page, access, state, AppPolicies.HasFallback(project), []);
        if (changes.Inserts.Count == 0)
        {
            Expect(changes);
            if (flags.Json) Print(ChangesetJson(changes, !flags.DryRun));
            else output.WriteLine($"Nothing to change: {path} is open to {(access.Kind == "Policy" ? "people with " + access.Shown : access.Kind == "Everyone" ? "everyone" : "anyone logged in")} already.");
            return 0;
        }
        return Edited(changes, project, flags, stdin: false);
    }

    // A page's file as given: from the app's folder, the server project's, or the .Client project's.
    static string PagePath(ProjectInfo project, string given)
    {
        var path = given.Replace('\\', '/').TrimStart('.', '/');
        if (Path.IsPathRooted(given)) path = Path.GetRelativePath(project.Directory!, Path.GetFullPath(given)).Replace('\\', '/');
        if (!path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)) throw new UsageException($"--access is a page's: give its .razor file, such as Components/Pages/Reports.razor, not \"{given}\".");
        foreach (var candidate in new[] { path, project.Host + path, project.Client is { } c ? c + path : null }.OfType<string>())
            if (project.ReadFile(candidate) is not null) return candidate;
        throw new UsageException($"{given} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
    }
}
