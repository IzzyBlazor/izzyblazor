using System.Text.Json;
using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add page reports <Model> (Pro).
sealed partial class Cli
{
    int AddReports(Args args)
    {
        var flags = Flags(args);
        var project = args.Take("project");
        if (!HasPro)
        {
            error.WriteLine("The reports page (izzy add page reports) comes with IzzyBlazor Pro. If your account has Pro, run izzy login.");
            return 3;
        }
        var item = Catalog["reports"];
        var settings = Settings(item.Manifest, args);
        var sample = settings.FirstOrDefault(s => s.Key.Equals("Sample", StringComparison.OrdinalIgnoreCase)).Value is { } asked && asked.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (sample && args.Words.Count > 3)
            throw new UsageException($"--sample brings its own model, {Crud.ReportSample}, so it takes no model's name: izzy add page reports --sample. For reports on a class of yours, leave out --sample.");
        if (!sample && args.Words.Count != 4)
            throw new UsageException("Usage: izzy add page reports <Model>, such as izzy add page reports Order. With no model yet, izzy add page reports --sample brings its own orders.");
        var app = WithVersion(ProjectInfo.FromProject(FindProject(project)));
        if (!ReferencesIzzyBlazor(File.ReadAllText(Path.Combine(app.Directory!, app.Host, app.Name + ".csproj"))))
            throw new UsageException($"{app.Name}.csproj doesn't reference IzzyBlazor. Run izzy init first.");
        var onDisk = app.ReadFile;
        if (sample) app = Crud.WithReportSample(app, item);
        var model = sample ? Crud.ReportSample : args.Words[3];
        // The page's last run says what this one isn't given.
        foreach (var (key, value) in LastReport(app, model))
            if (!settings.Keys.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))) settings[key] = value;
        var notes = new List<string>();
        var written = new List<string>();
        app = Crud.PrepareReport(app, model, settings, notes, written);
        // The sample's model is read as if it were there, and written since it isn't.
        var changes = PostgresDates.Add(Generator.Generate(item, settings, app with { ReadFile = onDisk }, null, BlockMerge(app)), app, notes);
        // What was made is said by the run that makes it, not by one that changes nothing.
        if (changes.Creates.Count > 0 || changes.Inserts.Count > 0) notes.InsertRange(0, written);
        if (notes.Count > 0)
            changes = new Changeset
            {
                Creates = changes.Creates, Inserts = changes.Inserts, Packages = changes.Packages, Conflicts = changes.Conflicts,
                Warnings = [.. notes, .. changes.Warnings], Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
            };
        return Finish(item, changes, app, app.Directory!, existing: true, flags);
    }

    // What .izzy/items.json has of the model's reports page: its settings, but for the sample's.
    static Dictionary<string, string> LastReport(ProjectInfo app, string model)
    {
        try
        {
            var entry = (JsonNode.Parse(app.ReadFile(".izzy/items.json") ?? "{}")?["items"] as JsonArray ?? [])
                .LastOrDefault(i => (string?)i?["id"] == "reports" && (string?)i?["settings"]?["Model"] == model)?["settings"] as JsonObject;
            return entry?.Where(s => s.Key is not ("Sample" or "Model") && s.Value is not null && s.Value.ToString().Length > 0).ToDictionary(s => s.Key, s => s.Value!.ToString()) ?? [];
        }
        catch (JsonException) { return []; }
    }
}
