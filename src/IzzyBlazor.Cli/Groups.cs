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
        ("database", ["show", "add", "set", "check", "update", "copy", "tables", "pull"], "the app's database"),
        ("auth", ["show", "add", "set", "remove"], "how the app logs people in"),
        ("policy", ["list", "add", "set", "rename", "remove"], "who may open a page"),
        ("user", ["list", "add", "set"], "the accounts in the app's database"),
        ("email", ["show", "add", "set", "check"], "the email the app sends"),
        ("color", ["list", "add", "rename", "remove"], "the app's own colors"),
        ("preview", ["show", "add", "persona"], "who the app runs as in Development: a role, a policy's holder or signed out"),
    ];

    static bool IsGroup(string word) => Groups.Any(g => g.Group == word);

    // izzy database set --host db: the handler is the one for set database, which reads the verb first.
    int Group(Args args)
    {
        var group = Groups.First(g => g.Group == args.Words[0]);
        var verb = args.Words.Count > 1 ? args.Words[1].ToLowerInvariant() : group.Verbs[0];
        if (!group.Verbs.Contains(verb))
            throw new UsageException($"izzy {group.Group} takes {string.Join(", ", group.Verbs)}, not \"{args.Words[1]}\": {group.What}. izzy {group.Group} --help says more.");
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
            case ("database", "update"): As("database", "update"); return DatabaseUpdate(args);
            case ("database", "copy"): As("database", "copy"); return DatabaseCopy(args);
            case ("database", "tables"): As("database", "tables"); return DatabaseTables(args);
            case ("database", "pull"): As("database", "pull"); return DatabasePull(args);
            case ("auth", "show"): As("describe", "auth"); return DescribeAuth(args);
            case ("auth", "add"): As("add", "auth"); return AddAuth(args);
            case ("auth", "set"): As("set", "auth"); return SetAuth(args);
            case ("auth", "remove"): As("remove", "auth"); return RemoveAuth(args);
            case ("policy", "list"): As("list", "policy"); return ListPolicies(args);
            case ("policy", "add"): As("add", "policy"); return AddPolicy(args);
            case ("policy", "set"): As("set", "policy"); return SetPolicy(args);
            case ("policy", "rename"): As("rename", "policy"); return RenamePolicy(args);
            case ("policy", "remove"): As("remove", "policy"); return RemovePolicy(args);
            case ("user", "list"): As("list", "users"); return ListUsers(args);
            case ("user", "add"): As("add", "user"); return AddUser(args);
            case ("user", "set"): As("set", "user"); return SetUser(args);
            case ("email", "show" or "check"): As("describe", "email"); return DescribeEmail(args);
            case ("email", "add"): As("add", "email"); return ChangeEmail(args, add: true);
            case ("email", "set"): As("set", "email"); return ChangeEmail(args, add: false);
            case ("preview", "show"): As("preview", "show"); return ShowPreview(args);
            case ("preview", "add"): As("preview", "add"); return AddPreview(args);
            case ("preview", "persona"): As("preview", "persona"); return PreviewPersonaCommand(args);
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
            ["add", "block" or "layout", var id] => ["describe", w[1], id],
            // izzy add page legal --help --json: a page template's settings, as show page legal --json gives them.
            ["add", "page", var id] when Catalog.Items.TryGetValue(id, out var template) && template.Manifest.Kind == ItemKind.Page => ["describe", "page", id],
            ["new", "starter" or "kit", var id] => ["describe", w[1], id],
            ["init"] => ["describe", "init"],
            ["color", "add", ..] => ["describe", "token"],
            _ => null,
        };
        // izzy policy add --help --json: policy add's settings, with the app's roles.
        if (w is ["policy", "add" or "set", ..]) return DescribePolicy(args, set: w[1] == "set");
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
        "starter" or "kit" or "layout" or "block" or "component" => new UsageException($"izzy describe {word} is izzy show {word} now: izzy show {word} {id ?? "<id>"}."),
        "tokens" => new UsageException("izzy describe tokens is izzy list tokens now."),
        "icons" => new UsageException($"izzy describe icons is izzy list icons now: izzy list icons {id ?? "<word>"}."),
        "token" => new UsageException("izzy describe token is izzy color add --help --json now."),
        "page" or "razor" or "crud" => new UsageException($"izzy describe {word} is izzy add {word} --help --json now."),
        "init" => new UsageException("izzy describe init is izzy init --help --json now."),
        "app" or "database" or "auth" or "email" => new UsageException($"izzy describe {word} is izzy {word} now{(word is "database" or "email" ? $", and --check is izzy {word} check" : "")}."),
        _ => new UsageException($"izzy describe is izzy show now: izzy show {word} {id ?? "<id>"}."),
    };
}
