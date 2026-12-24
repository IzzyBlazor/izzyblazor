using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add page help-center (Pro).
sealed partial class Cli
{
    int AddHelpCenter(Args args)
    {
        const string usage = "izzy add page help-center [--route <path>] [--contact <address>] [--votes false] [--sample] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        if (!HasPro)
        {
            error.WriteLine("The help center (izzy add page help-center) comes with IzzyBlazor Pro. If your account has Pro, run izzy login.");
            return 3;
        }
        var item = Catalog["help-center"];
        var settings = Settings(item.Manifest, args);
        var project = AppProject();
        var change = AppHelpCenter.Add(project, Auth.Read(project, userSecrets), item, settings);
        var changes = change.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, item.Manifest);
            json["route"] = "/" + change.Route;
            json["adminRoute"] = change.AdminRoute is { } editor ? "/" + editor : null;
            json["context"] = change.Context;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} has a help center (/{change.Route}).");
            if (!flags.Json) foreach (var note in change.Notes) output.WriteLine(note);
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            if (!flags.Json) foreach (var note in change.Notes) output.WriteLine(note);
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        Record(project.Directory!, item.Manifest, new Changeset
        {
            Creates = [.. change.ItemFiles.Select(p => new FileCreate(p, null, null))], Inserts = [], Packages = [], Conflicts = [], Warnings = [], Settings = changes.Settings,
        });
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in change.Notes) output.WriteLine(note);
        return 0;
    }
}
