namespace IzzyBlazor.Cli;

/// <summary>A wrong command line: the message says what to type instead.</summary>
sealed class UsageException(string message) : Exception(message);

/// <summary>
/// A command line split into words before the first option (the command and item) and options. An option takes
/// the next word as its value unless that word starts with "-" and isn't a number (<c>--min -5</c>); the CLI's
/// own switches never take one.
/// </summary>
sealed class Args
{
    static readonly HashSet<string> Switches = ["json", "dry-run", "diff", "overwrite", "help", "version", "no-build", "no-browser", "tag", "stdin", "all", "run", "pro", "yes", "global", "suggest", "build", "logout", "check", "force", "password-stdin", "client-secret-stdin"];
    static readonly Dictionary<string, string> Short = new() { ["n"] = "name", ["o"] = "output", ["h"] = "help" };

    public List<string> Words { get; } = [];

    /// <summary>Options by name without dashes, in the order given; a switch or a bare option has a null value.</summary>
    public List<(string Name, string? Value)> Options { get; } = [];

    public static Args Parse(string[] args)
    {
        var parsed = new Args();
        // Words after an option (izzy audit --as Admin <url>): the line is said back with its words first.
        var late = new List<int>();
        // A switch given a value as the next word (--overwrite true): where it is, and its name.
        (int At, string Name)? switchBefore = null;
        for (var i = 0; i < args.Length; i++)
        {
            var word = args[i];
            string? name = word.StartsWith("--", StringComparison.Ordinal) ? word[2..]
                : word.StartsWith('-') && word.Length > 1 ? (Short.TryGetValue(word[1..], out var full) ? full : throw new UsageException($"Unknown option {word}. izzy help <command> lists its options."))
                : null;
            if (name is null)
            {
                if (parsed.Options.Count > 0)
                {
                    if (late.Count == 0 && switchBefore is { } s && s.At == i - 1 && word.ToLowerInvariant() is "true" or "false" or "yes" or "no" or "on" or "off")
                        throw new UsageException(word.Equals("false", StringComparison.OrdinalIgnoreCase)
                            ? $"--{s.Name} takes no value: leave it out for false."
                            : $"--{s.Name} takes no value: leave out \"{word}\".");
                    late.Add(i);
                }
                else parsed.Words.Add(word);
                continue;
            }
            string? value = null;
            var equals = name.IndexOf('=');
            if (equals >= 0) (name, value) = (name[..equals], name[(equals + 1)..]);
            // izzy app set --version 1.2.0: the app's version, not izzy's. izzy list --tag Marketing: a tag, where
            // izzy add component's --tag is a switch.
            else if ((!Switches.Contains(name) || (name == "version" && parsed.Words is ["app", "set"]) || (name == "tag" && parsed.Words is ["list", ..])) && i + 1 < args.Length && (!args[i + 1].StartsWith('-') || Number(args[i + 1]))) value = args[++i];
            parsed.Options.Add((name.ToLowerInvariant(), value));
            if (value is null && equals < 0 && Switches.Contains(name)) switchBefore = (i, name);
        }
        if (late.Count > 0)
        {
            static string Shown(string word) => word.Length == 0 || word.Any(char.IsWhiteSpace) ? $"\"{word}\"" : word;
            var words = parsed.Words.Concat(late.Select(i => args[i]));
            var options = args.Skip(parsed.Words.Count).Where((_, i) => !late.Contains(i + parsed.Words.Count));
            throw new UsageException($"\"{args[late[0]]}\" comes after an option. Put the command's words first: izzy {string.Join(' ', words.Concat(options).Select(Shown))}");
        }
        return parsed;
    }

    // -5 and -.5 are values, not options.
    static bool Number(string word) => word.Length > 1 && (char.IsAsciiDigit(word[1]) || (word[1] == '.' && word.Length > 2 && char.IsAsciiDigit(word[2])));

    public bool Has(string name) => Options.Any(o => o.Name == name);

    /// <summary>The value of a CLI option (not a setting), removing it so what's left are settings.</summary>
    public string? Take(string name)
    {
        var index = Options.FindIndex(o => o.Name == name);
        if (index < 0) return null;
        var value = Options[index].Value ?? throw new UsageException($"--{name} needs a value.");
        Options.RemoveAt(index);
        return value;
    }

    /// <summary>Whether a switch was given, removing it; <c>--overwrite=false</c> is not given.</summary>
    public bool Switch(string name)
    {
        var given = Options.Where(o => o.Name == name).ToList();
        Options.RemoveAll(o => o.Name == name);
        return given.Count > 0 && !given.Any(o => string.Equals(o.Value, "false", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The names the CLI takes for itself, which no item's setting may be given under.</summary>
    public static bool Reserved(string name) =>
        Switches.Contains(name) || Short.ContainsKey(name) || name is "project" or "at" or "expect" or "kind" or "example" or "unset" or "to" or "with";
}
