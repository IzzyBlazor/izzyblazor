using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add page audit-log (Pro).
sealed partial class Cli
{
    int AddAuditLog(Args args)
    {
        const string usage = "izzy add page audit-log [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        if (!HasPro)
        {
            error.WriteLine("The audit log (izzy add page audit-log) comes with IzzyBlazor Pro. If your account has Pro, run izzy login.");
            return 3;
        }
        var project = AppProject();
        var item = Catalog["audit-log"];
        var change = AppAuditLog.Add(project, Auth.Read(project, userSecrets), item);
        if (AppUsers.MadeWithout(project, "the audit log") is { } later) change.Notes.Add(later);
        var changes = change.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, item.Manifest);
            json["page"] = project.Host + AppAuditLog.Page;
            json["route"] = "/" + AppAuditLog.Route;
            json["policy"] = AppAuditLog.Policy;
            json["context"] = change.Context;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} has the audit log (/{AppAuditLog.Route}).");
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
