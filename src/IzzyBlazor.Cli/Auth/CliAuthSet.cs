using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy auth set --forwarded-headers [--proxy <address or network>]...
sealed partial class Cli
{
    int SetAuth(Args args)
    {
        const string usage = "izzy auth set --forwarded-headers [--proxy <address|network> ...] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        if (!args.Switch("forwarded-headers")) throw new UsageException($"Say what to set. Usage: {usage}");
        var given = new List<string>();
        while (args.Take("proxy") is { } proxy) given.Add(proxy);
        NoSettings(args);
        var proxies = Auth.Proxies(given);
        var project = AppProject();
        var state = Auth.Read(project, userSecrets);
        var changes = Auth.SetForwardedHeaders(state, proxies);
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(ChangesetWriter.Diff(changes, project));
        if (flags.Json) Print(ChangesetJson(changes, write));
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Inserts.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {state.ProgramCs} reads the proxy's headers.");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (!flags.Json) Summary(changes, "Created", "Changed", "Added package");
        return 0;
    }
}
