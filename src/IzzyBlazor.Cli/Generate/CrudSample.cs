using System.Text;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add crud --sample: pages with no model and no database. The model is the crud item's own Data/{{Model}}.cs, a
/// Customer, read here before it's written as crud reads one of the app's; Data/{{Model}}Samples.cs is what the memory
/// store starts with. Both are written once: a run again leaves them as the developer has them.
/// </summary>
static class CrudSample
{
    /// <summary>The model it brings.</summary>
    public const string Model = "Customer";

    const string Template = "Data/{{Model}}.cs";

    /// <summary>The file of the records the memory store starts with, from the app's folder.</summary>
    public static string Records(ProjectInfo project, string model) => $"{project.Host}Data/{model}Samples.cs";

    /// <summary>The model to make pages for: the sample's with --sample, which takes no other. Adds it to the words.</summary>
    public static bool Asked(Args args)
    {
        if (args.Options.LastOrDefault(o => o.Name == "sample") is not { Name: not null } given) return false;
        if ("false".Equals(given.Value, StringComparison.OrdinalIgnoreCase)) return false;
        if (args.Words.Count > 2 || given.Value is { } value && !value.Equals("true", StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"--sample brings its own model, {Model}, so it takes no model's name: izzy add crud --sample. For pages over a class of yours, leave out --sample.");
        args.Words.Add(Model);
        return true;
    }

    /// <summary>
    /// The app as it will be with the sample's model in it, for crud to read; as it is when an earlier run put it
    /// there. Refused when the app has a Customer of its own.
    /// </summary>
    public static ProjectInfo In(ProjectInfo project, ItemDefinition item, Dictionary<string, string> settings)
    {
        var store = settings.GetValueOrDefault("Store") ?? "";
        if (store.ToLowerInvariant() is "ef" or "dapper")
            throw new UsageException($"--sample keeps its records in memory, with no database, so it doesn't go with --store {store.ToLowerInvariant()}. For records in a database, give a model of yours: izzy add crud <Model> --store {store.ToLowerInvariant()}.");
        var declared = Crud.SourceFiles(project).Select(f => (f.Path, Name: Regex.Match(f.Text, $@"^[^\S\n]*(?:\w+[^\S\n]+)*(?:class|record|struct|enum|interface)[^\S\n]+(?<name>{Model}(?:Status)?)\b", RegexOptions.Multiline).Groups["name"].Value))
            .FirstOrDefault(f => f.Name.Length > 0);
        if (declared.Name == Model && project.ReadFile(Records(project, Model)) is not null) return project;
        if (declared.Path is not null)
            throw new UsageException($"{project.Name} has a {declared.Name} already ({declared.Path}), and --sample writes its own. " + (declared.Name == Model
                ? $"For pages over yours, leave out --sample: izzy add crud {Model}." : "Rename yours, or make pages for a model of yours: izzy add crud <Model>."));
        // Without an account the item has no files; the generator says so when it's made.
        if (!item.Files.TryGetValue(Template, out var bytes)) return project;
        var http = store.Equals("Http", StringComparison.OrdinalIgnoreCase) && project.Client is not null;
        var path = (http ? project.Client : project.Host) + $"Data/{Model}.cs";
        var text = Encoding.UTF8.GetString(bytes).Replace("{{StoreNamespace}}", (http ? project.ClientNamespace : project.RootNamespace) + ".Data", StringComparison.Ordinal);
        var read = project.ReadFile;
        return project with { ReadFile = p => p == path ? text : read(p), Added = new Dictionary<string, string> { [path] = text } };
    }
}
