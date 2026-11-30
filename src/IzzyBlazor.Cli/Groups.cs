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
        ("database", ["show", "add", "set", "check"], "the app's database"),
        ("auth", ["show", "add"], "how the app signs people in"),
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
        // check is describe's --check.
        if (verb == "check") args.Options.Add(("check", null));
        switch (group.Group, verb)
        {
            case ("app", "show"): As("describe", "app"); return DescribeApp(args);
            case ("app", "set"): As("set", "app"); return SetApp(args);
            case ("database", "show" or "check"): As("describe", "database"); return DescribeDatabase(args);
            case ("database", "add"): As("add", "database"); return ChangeDatabase(args, add: true);
            case ("database", "set"): As("set", "database"); return ChangeDatabase(args, add: false);
            case ("auth", "show"): As("describe", "auth"); return DescribeAuth(args);
            case ("auth", "add"): As("add", "auth"); return AddAuth(args);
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
        var group = noun.ToLowerInvariant() switch { "token" or "tokens" => "color", "users" => null, var n => n };
        return new UsageException(group is null
            ? "izzy add users-page adds the Users page."
            : $"The app's {Groups.First(g => g.Group == group).What} are izzy {group}'s: izzy {group} {(verb == "describe" ? "" : verb == "set" && group == "user" ? "set <email>" : verb)}".TrimEnd() + ". izzy --help lists the commands.");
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
            ["add", "block", var id] => ["describe", "block", id],
            ["new", "starter" or "kit", var id] => ["describe", w[1], id],
            ["init"] => ["describe", "init"],
            ["color", "add", ..] => ["describe", "token"],
            _ => null,
        };
        if (described is null) return null;
        args.Switch("help");
        // izzy add crud Customer --help --json: the defaults for that model.
        if (w is ["add", "crud", _] && !args.Has("model")) args.Options.Add(("model", args.Words[2]));
        args.Words.Clear();
        args.Words.AddRange(described);
        return described[1] == "token" ? DescribeToken(args) : Describe(args);
    }
}
