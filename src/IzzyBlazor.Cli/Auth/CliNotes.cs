using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add page notes (Pro).
sealed partial class Cli
{
    int AddNotes(Args args)
    {
        const string usage = "izzy add page notes [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        if (!HasPro)
        {
            error.WriteLine("Notes (izzy add page notes) come with IzzyBlazor Pro. If your account has Pro, run izzy login.");
            return 3;
        }
        var project = AppProject();
        var item = Catalog["notes"];
        var change = AppNotes.Add(project, Auth.Read(project, userSecrets), item);
        var changes = change.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, item.Manifest);
            json["section"] = project.Host + AppNotes.Section;
            json["context"] = change.Context;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} has notes ({AppNotes.Section}).");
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
            Creates = [.. change.ItemFiles.Select(p => new FileCreate(p, null, null))], Inserts = [], Packages = [], Conflicts = [], Warnings = [],
        });
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in change.Notes) output.WriteLine(note);
        return 0;
    }
}
