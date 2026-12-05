using IzzyBlazor.Generation;
using System.Text.Json.Nodes;

namespace IzzyBlazor.Cli;

// The app's services, a group each, the noun first (izzy database set, izzy email add smtp), as clig.dev, Azure,
// gcloud and .NET 10's dotnet package add have it: the group says what a verb changes. A group alone shows its
// state. Commands that write code into the app (add page, add block) keep the verb first.
sealed partial class Cli
{
    /// <summary>Each group, its verbs (the first is what the group alone runs) and what it's for.</summary>
    static readonly (string Group, string[] Verbs, string What)[] Groups =
    [
        ("app", ["show", "set"], "the app's name, icons and description"),
        ("database", ["show", "add", "set", "check", "tables", "pull"], "the app's database"),
        ("auth", ["show", "add", "set"], "how the app logs people in"),
        ("policy", ["list", "add"], "who may open a page"),
        ("user", ["set"], "an account in the app's database"),
        ("email", ["show", "add", "set", "check"], "the email the app sends"),
        ("color", ["list", "add", "rename", "remove"], "the app's own colors"),
    ];

    static bool IsGroup(string word) => Groups.Any(g => g.Group == word);

    // izzy database set --host db: the handler is the one for set database, which reads the verb first.
    int Group(Args args)
    {
        var group = Groups.First(g => g.Group == args.Words[0]);
        var verb = args.Words.Count > 1 ? args.Words[1].ToLowerInvariant() : group.Verbs[0];
        if (!group.Verbs.Contains(verb))
            throw new UsageException($"izzy {group.Group} takes {string.Join(", ", group.Verbs)}, not \"{args.Words[1]}\": {group.What}. izzy {group.Group} --help says more.");
        if (group.Group == "user" && args.Words.Count == 1)
            throw new UsageException("Usage: izzy user set <email> [--confirm-email] [--role <Role> ...]");
        var rest = args.Words.Skip(2).ToList();
        void As(params string[] words)
        {
            args.Words.Clear();
            args.Words.AddRange(words);
            args.Words.AddRange(rest);
        }
        // check is describe's --check, which the groups take as a verb.
        if (args.Has("check")) throw new UsageException($"izzy {group.Group} check tests it: check is a command of its own now.");
        if (verb == "check") args.Options.Add(("check", null));
        switch (group.Group, verb)
        {
            case ("app", "show"): As("describe", "app"); return DescribeApp(args);
            case ("app", "set"): As("set", "app"); return SetApp(args);
            case ("database", "show" or "check"): As("describe", "database"); return DescribeDatabase(args);
            case ("database", "add"): As("add", "database"); return ChangeDatabase(args, add: true);
            case ("database", "set"): As("set", "database"); return ChangeDatabase(args, add: false);
            case ("database", "tables"): As("database", "tables"); return DatabaseTables(args);
            case ("database", "pull"): As("database", "pull"); return DatabasePull(args);
            case ("auth", "show"): As("describe", "auth"); return DescribeAuth(args);
            case ("auth", "add"): As("add", "auth"); return AddAuth(args);
            case ("auth", "set"): As("set", "auth"); return SetAuth(args);
            case ("policy", "list"): As("list", "policy"); return ListPolicies(args);
            case ("policy", "add"): As("add", "policy"); return AddPolicy(args);
            case ("user", "set"): As("set", "user"); return SetUser(args);
            case ("email", "show" or "check"): As("describe", "email"); return DescribeEmail(args);
            case ("email", "add"): As("add", "email"); return ChangeEmail(args, add: true);
            case ("email", "set"): As("set", "email"); return ChangeEmail(args, add: false);
            case ("color", "list"): As("list", "tokens"); return ListTokens(args);
            case ("color", "add"): As("add", "token"); return AddToken(args);
            case ("color", "rename"): As("rename", "token"); return ChangeToken(args);
            default: As("remove", "token"); return ChangeToken(args);
        }
    }

    // A service under a verb, as izzy had them: the group's command instead.
    static UsageException MovedToGroup(string verb, string noun)
    {
        noun = noun.ToLowerInvariant();
        var now = (verb, noun) switch
        {
            (_, "users") => "izzy add page users",
            ("describe", "token" or "tokens") => "izzy color",
            ("describe", _) => $"izzy {noun}",
            (_, "token") => $"izzy color {verb}",
            _ => $"izzy {noun} {verb}",
        };
        return new UsageException($"izzy {verb} {noun} is {now} now. izzy --help lists the commands.");
    }

    // izzy policy: the app's policies, each with who has it.
    int ListPolicies(Args args)
    {
        Words(args, 2, "izzy policy [list] [--project <path>] [--json]");
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var policies = AppPolicies.Read(project);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = IzzyBlazor.Generation.Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["path"] = policies.Text is not null ? policies.Path : null,
                ["policies"] = new JsonArray([.. policies.Policies.Select(p => (JsonNode)new JsonObject
                {
                    ["name"] = p.Name, ["roles"] = new JsonArray([.. p.Roles.Select(r => (JsonNode)r)]), ["authenticated"] = p.Authenticated,
                    ["claims"] = new JsonArray([.. p.Claims.Select(c => (JsonNode)new JsonObject { ["type"] = c.Type, ["values"] = new JsonArray([.. c.Values.Select(v => (JsonNode)v)]) })]),
                    ["rule"] = AppPolicies.Describe(p),
                })]),
            });
            return 0;
        }
        if (policies.Policies.Count == 0)
        {
            output.WriteLine($"{project.Name} has no policies. izzy policy add <Name> --role <Role> adds one.");
            return 0;
        }
        foreach (var p in policies.Policies) output.WriteLine($"  {p.Name,-20}{AppPolicies.Describe(p)}");
        output.WriteLine();
        output.WriteLine($"In {policies.Path}. izzy policy add <Name> adds one; izzy set <page> --access <Policy> puts a page behind it.");
        return 0;
    }
}

sealed partial class Cli
{
    // --help --json on a command that takes settings: describe's schema for it. Null for a command without one,
    // whose --help is its usage.
    int? Schema(Args args)
    {
        var w = args.Words.Select(x => x.ToLowerInvariant()).ToList();
        string[]? described = w switch
        {
            ["add", "page"] or ["add", "razor"] or ["add", "crud", ..] => ["describe", w[1]],
            // izzy add page list Customer --help --json: crud's settings, as the part takes them.
            ["add", "page", "list" or "details" or "form", ..] => ["describe", "crud"],
            ["add", "block", var id] => ["describe", "block", id],
            // izzy add page legal --help --json: a page template's settings, as show page legal --json gives them.
            ["add", "page", var id] when Catalog.Items.TryGetValue(id, out var template) && template.Manifest.Kind == ItemKind.Page => ["describe", "page", id],
            ["new", "starter" or "kit", var id] => ["describe", w[1], id],
            ["init"] => ["describe", "init"],
            ["color", "add", ..] => ["describe", "token"],
            _ => null,
        };
        if (described is null)
        {
            // A service's settings are in its own --json; the rest take no settings of their own.
            if (w.Count > 1 && IsGroup(w[0]) && w[1] is "add" or "set" && w[0] is "app" or "database" or "auth" or "email")
                throw new UsageException($"izzy {w[0]} --json gives {w[0]} {w[1]}'s settings as JSON Schema, under settings.");
            throw new UsageException($"izzy {string.Join(' ', args.Words)} has no settings schema: izzy help {string.Join(' ', args.Words.Take(2))} gives its usage.");
        }
        args.Switch("help");
        // izzy add crud Customer --help --json: the defaults for that model.
        if (w is ["add", "crud", _] && !args.Has("model")) args.Options.Add(("model", args.Words[2]));
        if (w is ["add", "page", "list" or "details" or "form", ..])
        {
            _describedPart = char.ToUpperInvariant(w[2][0]) + w[2][1..];
            if (w.Count == 4 && !args.Has("model")) args.Options.Add(("model", args.Words[3]));
        }
        args.Words.Clear();
        args.Words.AddRange(described);
        return described[1] == "token" ? DescribeToken(args) : Describe(args);
    }
}

sealed partial class Cli
{
    // izzy describe <word>: what to type now.
    static UsageException Described(string word, string? id) => word switch
    {
        "starter" or "kit" or "block" or "component" => new UsageException($"izzy describe {word} is izzy show {word} now: izzy show {word} {id ?? "<id>"}."),
        "tokens" => new UsageException("izzy describe tokens is izzy list tokens now."),
        "icons" => new UsageException($"izzy describe icons is izzy list icons now: izzy list icons {id ?? "<word>"}."),
        "token" => new UsageException("izzy describe token is izzy color add --help --json now."),
        "page" or "razor" or "crud" => new UsageException($"izzy describe {word} is izzy add {word} --help --json now."),
        "init" => new UsageException("izzy describe init is izzy init --help --json now."),
        "app" or "database" or "auth" or "email" => new UsageException($"izzy describe {word} is izzy {word} now{(word is "database" or "email" ? $", and --check is izzy {word} check" : "")}."),
        _ => new UsageException($"izzy describe is izzy show now: izzy show {word} {id ?? "<id>"}."),
    };
}
