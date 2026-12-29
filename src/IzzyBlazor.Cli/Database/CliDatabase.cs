using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy database add, database set and izzy database.
sealed partial class Cli
{
    // izzy new's settings, with what a database setting can't be: another database for a kit fixed to SQLite, or
    // LocalDB with a database that isn't SQL Server.
    Dictionary<string, string> NewDatabase(ItemManifest manifest, Args args)
    {
        if (args.Has("database") && manifest.Fixed.ContainsKey("Database"))
            throw new UsageException($"{manifest.Name} keeps its data in SQLite: its queries, sample data and migrations are written for it, so it takes no --database. izzy new starter blazor --database sqlserver (or postgres) starts an app on another, and izzy database set --new-migrations moves an app that has migrations of its own.");
        var settings = Settings(manifest, args);
        if (settings.TryGetValue("UseLocalDB", out var local) && local.Equals("true", StringComparison.OrdinalIgnoreCase)
            && settings.TryGetValue("Database", out var database) && database.ToLowerInvariant() is "sqlite" or "postgres")
            throw new UsageException($"--use-local-db is SQL Server LocalDB, and --database is {database}: give one of them.");
        return settings;
    }

    // The blazor starter's files, for the per-provider migrations and AppDbContext.
    byte[]? StarterFile(string path) =>
        Catalog.Items.TryGetValue("blazor", out var starter) && starter.Files.TryGetValue(path, out var bytes) ? bytes : null;

    // izzy database add --provider postgres --host db --user app --password-stdin; izzy database set --provider sqlserver.
    int ChangeDatabase(Args args, bool add)
    {
        var usage = add
            ? "izzy database add [--connection <Name>] [--provider sqlite|sqlserver|postgres] [--<setting> <value> ...] [--connection-string \"<string>\"] (izzy database lists the settings)"
            : "izzy database set [--connection <Name>] [--provider sqlite|sqlserver|postgres] [--<setting> <value> ...] [--connection-string \"<string>\"] (izzy database lists the settings)";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        var provider = args.Take("provider");
        var connection = args.Take("connection-string");
        var named = ConnectionOption(args);
        var force = args.Switch("force");
        var newMigrations = args.Switch("new-migrations");
        var fromStdin = args.Switch("password-stdin");
        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (option, value) in args.Options)
        {
            var field = Database.Fields.FirstOrDefault(f => f.Option == option || f.Name.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException($"The database has no setting --{option}. Settings: --connection, --provider, --connection-string, {string.Join(", ", Database.Fields.Select(f => "--" + f.Option))}, --password-stdin.");
            given[field.Name] = (value ?? (field.Type == "boolean" ? "true" : throw new UsageException($"--{field.Option} needs a value."))).Trim();
        }
        if (fromStdin)
        {
            if (given.ContainsKey("Password")) throw new UsageException("Give the password once: --password or --password-stdin.");
            var password = ReadStdin().TrimEnd('\r', '\n');
            if (password.Length == 0) throw new UsageException("--password-stdin read no password from standard input.");
            given["Password"] = password;
        }
        if (connection is not null && provider is null && add) throw new UsageException("Say which database the connection string is for: --provider sqlite, sqlserver or postgres.");
        var project = AppProject();
        var state = Database.Read(project, userSecrets, connectionName: named);
        Database.Change change;
        try
        {
            if (newMigrations && !flags.Json) output.WriteLine("Building a copy of the app to make its migration…");
            change = Database.Set(state, add, provider, connection, given, force, StarterFile, newMigrations);
        }
        catch (DatabaseRefusedException e)
        {
            if (flags.Json)
                Print(new JsonObject
                {
                    ["version"] = Generator.IzzyBlazorVersion, ["written"] = false, ["ok"] = false,
                    ["error"] = new JsonObject
                    {
                        ["kind"] = e.Kind, ["message"] = e.Message, ["migrations"] = new JsonArray([.. e.Migrations.Select(m => (JsonNode)m)]),
                        ["option"] = e.Kind == "own-migrations" ? "new-migrations" : null,
                    },
                });
            error.WriteLine(e.Message);
            return 1;
        }
        var changes = change.Changeset;
        Expect(changes);

        var secretNow = change.SecretsPath is { } secretsFile && File.Exists(secretsFile) ? Database.Secrets.Get(secretsFile, change.ConnectionName) : null;
        var secretChanges = change.WritesSecret ? secretNow != change.Secret : change.RemovesSecret;
        var write = !flags.DryRun;
        var key = $"ConnectionStrings:{change.ConnectionName}";
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["provider"] = change.Provider;
            json["connection"] = new JsonObject { ["name"] = change.ConnectionName, ["value"] = change.Masked };
            // Where the whole string goes, never the string.
            json["secrets"] = new JsonObject
            {
                ["id"] = change.SecretsId, ["path"] = change.SecretsPath, ["key"] = key,
                ["action"] = !secretChanges ? null : change.WritesSecret ? "set" : "remove", ["written"] = write && secretChanges,
            };
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            json["replaced"] = change.Replaced is not { } replaced ? null : new JsonObject
            {
                ["migrations"] = new JsonArray([.. replaced.Old.Select(m => (JsonNode)m)]),
                ["migration"] = replaced.New,
                ["custom"] = new JsonArray([.. replaced.Custom.Select(c => (JsonNode)new JsonObject { ["path"] = c.Path, ["line"] = c.Line, ["call"] = c.Call, ["text"] = c.Text })]),
            };
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && changes.Deletes.Count == 0 && !secretChanges)
        {
            if (!flags.Json) output.WriteLine(state.Named ? $"Nothing to change: {change.ConnectionName} is {Database.Title(change.Provider)} with this connection." : $"Nothing to change: the app's database is {Database.Title(change.Provider)} with this connection.");
            if (!flags.DryRun && state.Named) Database.RecordConnection(project.Directory!, change.ConnectionName, change.Provider, Json);
            return 0;
        }
        if (!write)
        {
            if (!flags.Json)
            {
                if (!flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
                if (secretChanges) output.WriteLine(change.WritesSecret ? $"Would put {key} in the user secrets of {project.Name}, password and all" : $"Would take {key} out of the user secrets of {project.Name}");
            }
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (secretChanges) Database.Secrets.Set(change.SecretsPath!, change.ConnectionName, change.WritesSecret ? change.Secret : null);
        // Another connection's provider, which no context says until a pull registers one.
        if (state.Named) Database.RecordConnection(project.Directory!, change.ConnectionName, change.Provider, Json);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        if (secretChanges) output.WriteLine(change.WritesSecret ? $"Put {key} in the user secrets of {project.Name} ({change.SecretsPath})" : $"Took {key} out of the user secrets of {project.Name}");
        output.WriteLine(state.Named ? $"{change.ConnectionName}, {Database.Title(change.Provider)}: {change.Masked}" : $"{Database.Title(change.Provider)}: {change.Masked}");
        foreach (var note in change.Notes) output.WriteLine(note);
        output.WriteLine(state.Named
            ? $"izzy database check --connection {change.ConnectionName} tests it; izzy database tables --connection {change.ConnectionName} lists its tables, and izzy database pull --connection {change.ConnectionName} --table <name> makes models of them (Pro)."
            : "izzy database check tests the connection.");
        return 0;
    }

    // --connection <Name>: another connection of the app's, a connection string's name.
    static string? ConnectionOption(Args args)
    {
        var name = args.Take("connection");
        if (name is not null && !Regex.IsMatch(name, @"^[A-Za-z_][\w.-]*$"))
            throw new UsageException($"--connection is a connection string's name, such as Legacy (ConnectionStrings:Legacy), not \"{name}\".");
        return name;
    }

    // Another connection named that the app doesn't have.
    static void NoConnection(Database.State state)
    {
        if (state.Named && state.Connection is null && state.Provider is null && state.Registration is null)
            throw new UsageException($"{state.Project.Name} has no connection {state.ConnectionName}. izzy database add --connection {state.ConnectionName} --provider sqlite|sqlserver|postgres adds it; izzy database lists the app's connections.");
    }

    // izzy database tables: what's in the database, as database pull would read it.
    int DatabaseTables(Args args)
    {
        Words(args, 2, "izzy database tables [--connection <Name>] [--schema <schema> ...] [--timeout <seconds>] [--project <path>] [--json]");
        var json = args.Switch("json");
        var named = ConnectionOption(args);
        var schemas = new List<string>();
        while (args.Take("schema") is { } s) schemas.Add(s);
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var timeout = TimeSpan.FromSeconds(30);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var t) && t is > 0 and <= 300 ? TimeSpan.FromSeconds(t) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        var project = AppProject();
        var state = Database.Read(project, userSecrets, connectionName: named);
        NoConnection(state);
        if (state.Provider is null) throw new UsageException("The app has no database: izzy database add adds one.");
        var read = Database.Tables(state, schemas, timeout);
        var ok = (bool)read["ok"]!;
        if (json)
        {
            var answer = new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["provider"] = state.Provider,
                ["connection"] = state.ConnectionName,
            };
            foreach (var (k, v) in read) answer[k] = v?.DeepClone();
            answer["warnings"] = new JsonArray([.. state.Warnings.Select(w => (JsonNode)w)]);
            answer["warningsDetail"] = WarningDetails.Of(state.Warnings);
            Print(answer);
            return ok ? 0 : 1;
        }
        if (!ok)
        {
            var e = read["error"]!;
            error.WriteLine($"izzy couldn't read the database ({(string)e["kind"]!}{((string?)e["field"] is { } f ? ", " + f : "")}): {(string)e["message"]!} izzy database check tests the connection.");
            return 1;
        }
        var tables = read["tables"]!.AsArray().Select(t => t!.AsObject()).ToList();
        var views = tables.Count(t => (string)t["kind"]! == "view");
        var defaultSchema = (string?)read["defaultSchema"];
        // The schema only when there's more than one, or the one isn't the default.
        var showSchema = tables.Select(t => (string?)t["schema"]).Distinct().Count() > 1 || tables.Any(t => (string?)t["schema"] is { } sc && sc != defaultSchema);
        string Name(JsonNode t) => (showSchema && (string?)t["schema"] is { } sc ? sc + "." : "") + (string)t["name"]!;
        output.WriteLine($"{(string?)read["database"] ?? project.Name} ({Database.Title(state.Provider)}, {state.ConnectionName}): {tables.Count - views} {(tables.Count - views == 1 ? "table" : "tables")}"
            + (views > 0 ? $", {views} {(views == 1 ? "view" : "views")}" : ""));
        if (tables.Count == 0)
        {
            output.WriteLine(schemas.Count > 0 ? $"Nothing in {string.Join(", ", schemas)}." : "The database is empty.");
            return 0;
        }
        output.WriteLine();
        var width = Math.Min(40, tables.Max(t => Name(t).Length)) + 2;
        foreach (var t in tables)
        {
            var columns = t["columns"]!.AsArray().Count;
            var line = $"  {Name(t).PadRight(width)}{columns,3} {(columns == 1 ? "column " : "columns")}";
            if ((string?)t["notPulled"] is { } why) line += $"  not pulled: {why}";
            else
            {
                line += $"  key {string.Join(", ", t["key"]!.AsArray().Select(k => (string)k!))}";
                var links = t["foreignKeys"]!.AsArray().Select(f => (string)f!["principal"]!["table"]! + ((string)f["onDelete"]! is var d && d != "no-action" ? $" ({d})" : "")).ToList();
                if (links.Count > 0) line += $"  → {string.Join(", ", links)}";
            }
            output.WriteLine(line);
            foreach (var note in t["notes"]!.AsArray()) output.WriteLine($"  {"".PadRight(width)}{(string)note!}");
        }
        output.WriteLine();
        var on = state.Named ? $" --connection {state.ConnectionName}" : "";
        output.WriteLine($"izzy database tables{on} --json gives each table's columns. izzy database pull{on} --table <name> makes models of the tables you choose (Pro).");
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        return 0;
    }

    // izzy database update: the app's migrations applied to its database, made first when it isn't there, with EF
    // Core's own runner in the app's runtime (Database.RunUpdate), so the dotnet-ef tool isn't needed.
    int DatabaseUpdate(Args args)
    {
        Words(args, 2, "izzy database update [--connection <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--json]");
        var json = args.Switch("json");
        var dryRun = args.Switch("dry-run");
        var named = ConnectionOption(args);
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var timeout = TimeSpan.FromSeconds(15);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var s) && s is > 0 and <= 300 ? TimeSpan.FromSeconds(s) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        var project = AppProject();
        var state = Database.Read(project, userSecrets, connectionName: named);
        NoConnection(state);
        if (state.Provider is null) throw new UsageException("The app has no database: izzy database add adds one.");
        if (state.Registration is null)
            throw new UsageException(state.Named
                ? $"No context of the app's reads {state.ConnectionName}, so it has no migrations to apply: it's a database to pull models from (izzy database pull --connection {state.ConnectionName})."
                : "izzy can't find the app's DbContext (AddDbContext<…> in Program.cs), so it doesn't know which migrations to apply.");
        var own = state.Own;
        if (own.Count == 0)
            throw new UsageException(state.Named
                ? $"{state.Registration.Context} has no migrations: its tables are the database's own, read by izzy database pull."
                : $"The app has no migrations yet: make one with {state.Ef("migrations add InitialCreate")}, then run izzy database update again.");

        var label = Database.Label(state) ?? state.ConnectionName;
        var answer = new JsonObject
        {
            ["version"] = Generator.IzzyBlazorVersion,
            ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
            ["provider"] = state.Provider,
            ["connection"] = state.ConnectionName,
            ["context"] = state.Registration.Context,
        };
        void Answer(JsonNode? database, IEnumerable<string> applied, bool created, bool written, IEnumerable<string> notes)
        {
            answer["ok"] = true;
            // SQLite's file as the app names it (its connection says main).
            answer["database"] = state.Provider == "sqlite" ? label : database?.DeepClone();
            answer["applied"] = new JsonArray([.. applied.Select(p => (JsonNode)p)]);
            answer["created"] = created;
            answer["written"] = written;
            answer["notes"] = new JsonArray([.. notes.Select(n => (JsonNode)n)]);
            Print(answer);
        }
        int Fail(JsonObject failed)
        {
            if (json)
            {
                foreach (var (k, v) in failed) answer[k] = v?.DeepClone();
                answer["applied"] = new JsonArray();
                answer["created"] = false;
                answer["written"] = false;
                Print(answer);
            }
            else
            {
                // The kind and field are for front ends; a person reads the message, with the setting it's about.
                var e = failed["error"]!;
                error.WriteLine($"izzy couldn't update the database{((string?)e["field"] is { } f ? $" ({f})" : "")}: {(string)e["message"]!}");
            }
            return 1;
        }
        static JsonObject Error(string message) => new() { ["ok"] = false, ["error"] = new JsonObject { ["kind"] = "other", ["field"] = null, ["message"] = message } };
        JsonObject ModelChanges() => new() { ["ok"] = false, ["error"] = new JsonObject { ["kind"] = "model-changes", ["field"] = null, ["message"] = Database.ModelChangesLine(state) } };
        static string Migrations(int n) => n == 1 ? "1 migration" : $"{n} migrations";

        // What the database has now: a missing database is made; anything else that fails is why nothing is done.
        var before = Database.Check(state, timeout);
        var missing = !(bool)before["ok"]! && (string?)before["error"]?["kind"] == "database-missing";
        if (!(bool)before["ok"]! && !missing) return Fail(before);
        List<string> pending = missing ? [.. own.Select(m => m.Id)] : [.. before["migrations"]!["pending"]!.AsArray().Select(p => (string)p!)];
        if (pending.Count == 0)
        {
            // The database has every migration, but the models can have changes none of them has (a kit's or a page's
            // tables, no migration added yet): then it isn't up to date. --dry-run doesn't build, so it doesn't ask.
            List<string> said = [$"Nothing to apply: {label} has all of the app's migrations ({own.Count})."];
            if (!dryRun)
            {
                if (!json) output.WriteLine($"Building {project.Name}…");
                var (changed, why) = Database.ModelChanges(state);
                if (changed == true) return Fail(ModelChanges());
                if (changed is null) said.Add($"izzy couldn't check whether the models have changes no migration has: {why}");
            }
            if (json) Answer(before["database"], [], false, false, said);
            else foreach (var line in said) output.WriteLine(line);
            return 0;
        }
        if (dryRun)
        {
            if (json) Answer(before["database"], pending, missing, false, []);
            else output.WriteLine((missing ? $"Would make {label} and apply {Migrations(pending.Count)}: " : $"Would apply {Migrations(pending.Count)} to {label}: ") + string.Join(", ", pending));
            return 0;
        }

        if (!json) output.WriteLine($"Building {project.Name}…");
        var (built, errors) = Database.Build(project);
        if (built is null) return Fail(Error($"{project.Name} doesn't build, so no migration was applied: {string.Join(" ", errors.Take(3))}"));
        var ef = Database.EfDll(built, out var design);
        if (!design) return Fail(Error($"{project.Name} doesn't reference Microsoft.EntityFrameworkCore.Design, which EF Core needs to apply migrations: dotnet add package Microsoft.EntityFrameworkCore.Design adds it."));
        if (ef is null) return Fail(Error($"izzy couldn't find EF Core's ef.dll beside it ({Path.Combine(AppContext.BaseDirectory, "ef")}) or in the app's packages. Add Microsoft.EntityFrameworkCore.Tools to the app (dotnet add package Microsoft.EntityFrameworkCore.Tools), or install izzy again."));
        if (Database.RunUpdate(state, built, ef) is { } failed) return Fail(Database.SaysModelChanges(failed) ? ModelChanges() : Error(failed));

        // What was applied: what was pending less what still is. EF Core said it applied them, so a check that
        // fails now (the network, a timeout) is a note: the update stands, as pending had it.
        var after = Database.Check(state, timeout);
        List<string> notes = [];
        List<string> applied;
        if ((bool)after["ok"]!)
        {
            var still = after["migrations"]!["pending"]!.AsArray().Select(p => (string)p!).ToList();
            applied = pending.Where(p => !still.Contains(p)).ToList();
            if (still.Count > 0) notes.Add($"{Migrations(still.Count)} still to apply: {string.Join(", ", still)}.");
        }
        else
        {
            applied = pending;
            notes.Add($"EF Core applied the migrations, but izzy couldn't check the database afterward: {(string?)after["error"]?["message"]} izzy database check checks it again.");
        }
        if (json)
        {
            Answer((bool)after["ok"]! ? after["database"] : before["database"], applied, missing, true, notes);
            return 0;
        }
        output.WriteLine((missing ? $"Made {label} and applied {Migrations(applied.Count)}: " : $"Applied {Migrations(applied.Count)} to {label}: ") + string.Join(", ", applied));
        foreach (var note in notes) output.WriteLine(note);
        return 0;
    }

    // izzy database copy --from <connection> --from-provider sqlite: the rows of the database the app used before.
    int DatabaseCopy(Args args)
    {
        const string usage = "izzy database copy --from <file or connection string> --from-provider sqlite|sqlserver|postgres [--password-stdin] [--connection <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--json]";
        Words(args, 2, usage);
        var json = args.Switch("json");
        var dryRun = args.Switch("dry-run");
        var fromStdin = args.Switch("password-stdin");
        var named = ConnectionOption(args);
        var text = args.Take("from");
        var provider = args.Take("from-provider")?.ToLowerInvariant();
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        if (string.IsNullOrWhiteSpace(text) || provider is null) throw new UsageException($"Say which database to copy from: {usage}");
        if (!Database.Providers.Contains(provider)) throw new UsageException($"--from-provider is sqlite, sqlserver or postgres, not \"{provider}\".");
        var timeout = TimeSpan.FromSeconds(15);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var s) && s is > 0 and <= 300 ? TimeSpan.FromSeconds(s) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        string? password = null;
        if (fromStdin && (password = ReadStdin().TrimEnd('\r', '\n')).Length == 0) throw new UsageException("--password-stdin read no password from standard input.");
        var project = AppProject();
        var to = Database.Read(project, userSecrets, connectionName: named);
        NoConnection(to);
        if (to.Provider is null) throw new UsageException("The app has no database: izzy database add adds one.");
        var from = Database.CopySource(to, provider, text, password);

        var label = Database.Label(to) ?? to.ConnectionName;
        if (!json) output.WriteLine($"{(dryRun ? "Reading" : "Copying")} {Database.Label(from) ?? "the old database"} ({Database.Title(provider)})…");
        var result = Database.Copy(from, to, timeout, dryRun);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["from"] = new JsonObject { ["provider"] = provider, ["connection"] = Database.Masked(provider, from.Connection!) },
                ["to"] = new JsonObject { ["provider"] = to.Provider, ["connection"] = to.ConnectionName, ["database"] = label },
                ["ok"] = result.Ok,
                ["written"] = result.Ok && !dryRun,
                ["tables"] = new JsonArray([.. result.Tables.Select(t => (JsonNode)new JsonObject { ["schema"] = t.Schema, ["name"] = t.Name, ["read"] = t.Read, ["written"] = t.Written })]),
                ["notes"] = new JsonArray([.. result.Notes.Select(n => (JsonNode)n)]),
                ["error"] = result.Ok ? null : new JsonObject
                {
                    ["kind"] = result.Kind, ["side"] = result.Side, ["field"] = result.Field, ["message"] = result.Message,
                    ["items"] = new JsonArray([.. result.Items.Select(i => (JsonNode)i)]),
                },
            });
            return result.Ok ? 0 : 1;
        }
        if (!result.Ok)
        {
            error.WriteLine($"izzy couldn't copy the data{(result.Side == "from" ? " (--from)" : "")}: {result.Message}");
            return 1;
        }
        static string Count(long n, string one, string many) => $"{n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";
        var withRows = result.Tables.Where(t => t.Read > 0).ToList();
        if (withRows.Count == 0) output.WriteLine("Nothing to copy: the app's tables have no rows there.");
        else
        {
            output.WriteLine($"{(dryRun ? "Would copy" : "Copied")} {Count(withRows.Sum(t => t.Read), "row", "rows")} in {Count(withRows.Count, "table", "tables")} to {label} ({Database.Title(to.Provider)}):");
            var width = withRows.Max(t => t.Name.Length) + 2;
            foreach (var t in withRows) output.WriteLine($"  {t.Name.PadRight(width)}{t.Read.ToString("N0", System.Globalization.CultureInfo.InvariantCulture),10}");
            var empty = result.Tables.Count - withRows.Count;
            if (empty > 0) output.WriteLine($"{Count(empty, "more table has", "more tables have")} no rows.");
        }
        foreach (var note in result.Notes) output.WriteLine(note);
        return 0;
    }

    // izzy database pull (Pro): models and a context for the tables picked, kept in step with the database.
    int DatabasePull(Args args)
    {
        const string usage = "izzy database pull [--table <name> ...] [--all] [--remove <name> ...] [--schema <schema> ...] [--connection <Name>] [--context <Name>] [--store ef|dapper] [--client] [--timeout <seconds>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]";
        Words(args, 2, usage);
        var flags = Flags(args);
        var add = new List<string>();
        while (args.Take("table") is { } t) add.Add(t);
        var remove = new List<string>();
        while (args.Take("remove") is { } r) remove.Add(r);
        var schemas = new List<string>();
        while (args.Take("schema") is { } s) schemas.Add(s);
        var all = args.Switch("all");
        var context = args.Take("context");
        var storeText = args.Take("store");
        bool? client = args.Has("client") ? args.Switch("client") : null;
        var named = ConnectionOption(args);
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        if (all && add.Count > 0) throw new UsageException("--all pulls every table it can, so it takes no --table.");
        var store = storeText?.ToLowerInvariant() switch
        {
            null => null,
            "ef" => "Ef",
            "dapper" => "Dapper",
            _ => throw new UsageException($"--store is ef (models and a context for EF Core, the default) or dapper (models for crud's Dapper store, with no context), not \"{storeText}\"."),
        };
        if (store == "Dapper" && context is not null) throw new UsageException("--context names the DbContext pull writes, and --store dapper writes none.");
        if (context is not null && !Regex.IsMatch(context, @"^[A-Z_a-z]\w*$")) throw new UsageException($"--context is a C# class name, such as NorthwindContext, not \"{context}\".");
        var timeout = TimeSpan.FromSeconds(30);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var sec) && sec is > 0 and <= 300 ? TimeSpan.FromSeconds(sec) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        if (!HasPro)
        {
            error.WriteLine("izzy database pull comes with IzzyBlazor Pro. Without it, dotnet ef dbcontext scaffold writes the models, and izzy add crud makes pages for each. If your account has Pro, run izzy login.");
            return 3;
        }
        var project = AppProject();
        // The connection: as given, else the one the pull was recorded with (its context's, or the only pull's).
        var records = Database.PullRecords(project);
        string Of(JsonObject r) => (string?)r["settings"]?["Connection"] ?? Database.DefaultName;
        // A pull for the store asked for; a connection's pull for the other is refused by the pull itself.
        if (store is not null && context is null) records = [.. records.Where(r => Database.StoreOf(r) == store)];
        var record = context is not null ? records.FirstOrDefault(r => (string?)r["settings"]?["Context"] == context)
            : named is not null ? records.Where(r => Of(r).Equals(named, StringComparison.OrdinalIgnoreCase)).Take(2).ToList() is [var only] ? only : null
            : records.Count switch
            {
                0 => null,
                1 => records[0],
                _ => throw new UsageException($"The app pulls into {string.Join(" and ", records.Select(r => $"{Database.LabelOf(r)} (from {Of(r)})"))}: say which with --context or --connection."),
            };
        var recordedConnection = record is null ? null : Of(record);
        if (named is not null && recordedConnection is not null && !named.Equals(recordedConnection, StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{Database.LabelOf(record!)} is pulled from {recordedConnection}, not {named}. A pull from {named} goes in a context of its own: give it --context <Name>.");
        var state = Database.Read(project, userSecrets, connectionName: named ?? recordedConnection);
        NoConnection(state);
        if (state.Provider is null || state.Registration is null && !state.Named) throw new UsageException("The app has no database: izzy database add adds one, on the database to pull from, or izzy database add --connection <Name> adds a connection to pull from beside it.");
        if (state.Provider is null) throw new UsageException($"izzy doesn't know which database {state.ConnectionName} is: izzy database set --connection {state.ConnectionName} --provider sqlite|sqlserver|postgres says.");
        var pull = Database.Pull(state, new Database.PullRequest { Add = add, Remove = remove, All = all, Schemas = schemas, Context = context, Store = store, Client = client, Timeout = timeout }, out var failed);
        if (pull is null)
        {
            var e = failed!["error"]!;
            if (flags.Json) Print(failed);
            else error.WriteLine($"izzy couldn't read the database ({(string)e["kind"]!}{((string?)e["field"] is { } f ? ", " + f : "")}): {(string)e["message"]!} izzy database check tests the connection.");
            return 1;
        }
        var changes = pull.Changeset;
        Expect(changes);
        var blocked = changes.Conflicts.Count > 0 && !flags.Overwrite;
        var write = !flags.DryRun && !blocked;
        var nothing = changes.Creates.Count == 0 && changes.Inserts.Count == 0 && changes.Deletes.Count == 0 && changes.Packages.Count == 0;
        var recordedSchemas = schemas.Count > 0 ? schemas
            : Database.PullRecords(project).FirstOrDefault(r => (string?)r["key"] == pull.Key)?["settings"]?["Schemas"] is JsonArray rs ? [.. rs.Select(x => (string)x!)] : [];
        if (flags.Diff) _data.Write(ChangesetWriter.Diff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["ok"] = true;
            json["context"] = pull.Context;
            json["store"] = pull.Store.ToLowerInvariant();
            json["folder"] = pull.Folder;
            json["tables"] = new JsonArray([.. pull.Tables.Select(t => (JsonNode)new JsonObject { ["schema"] = t.Schema, ["name"] = t.Name, ["class"] = pull.Classes.GetValueOrDefault(t.ToString()) })]);
            json["available"] = new JsonArray([.. pull.Available.Select(t => (JsonNode)new JsonObject { ["schema"] = t.Schema, ["name"] = t.Name })]);
            json["behind"] = new JsonArray([.. pull.Behind.Select(b => (JsonNode)new JsonObject
            {
                ["model"] = b.Model,
                ["added"] = new JsonArray([.. b.Added.Select(a => (JsonNode)a)]),
                ["removed"] = new JsonArray([.. b.Removed.Select(r => (JsonNode)new JsonObject
                {
                    ["property"] = r.Property,
                    ["uses"] = new JsonArray([.. r.Uses.Select(u => (JsonNode)new JsonObject { ["path"] = u.Path, ["line"] = u.Line })]),
                })]),
            })]);
            json["notes"] = new JsonArray([.. pull.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        if (blocked)
        {
            error.WriteLine($"These files were changed by hand since izzy wrote them, so nothing was written: {string.Join(", ", changes.Conflicts)}. "
                + $"Move your changes to a partial class beside them (Data/<Class>.cs){(pull.Context is null ? "" : " or to OnModelCreatingPartial")}, then pull again; --diff shows what pull would write, and --overwrite writes it over your changes.");
            return 2;
        }
        // A generated file written again is updated, not created.
        var existed = changes.Creates.Where(c => project.ReadFile(c.Path) is not null).Select(c => c.Path).ToHashSet();
        if (write && !nothing)
        {
            ChangesetWriter.Apply(changes, project.Directory!, flags.Overwrite);
            AddPackages(project.Directory!, changes, flags.Json);
        }
        // Recorded on every run that writes, so a table added or removed with no file to change is kept.
        if (!flags.DryRun) Database.RecordPull(project.Directory!, pull, recordedSchemas, Json);
        if (flags.Json) return 0;

        string Tables(IEnumerable<Database.PulledTable> list) => string.Join(", ", list);
        if (nothing) output.WriteLine($"Nothing to change: {(pull.Context is null ? pull.Label : "the models of " + pull.Context)} match the database.");
        else if (!write || !flags.Diff)
        {
            var would = write ? "" : "Would ";
            foreach (var c in changes.Creates) output.WriteLine($"{would}{(existed.Contains(c.Path) ? write ? "Updated" : "update" : write ? "Created" : "create")} {c.Path}");
            foreach (var path in changes.Inserts.Select(i => i.Path).Distinct()) output.WriteLine($"{would}{(write ? "Changed" : "change")} {path}");
            foreach (var path in changes.Deletes) output.WriteLine($"{would}{(write ? "Deleted" : "delete")} {path}");
            foreach (var package in changes.Packages) output.WriteLine($"{would}{(write ? "Added" : "add")} package {package.Id} {package.Version}");
        }
        output.WriteLine($"{(pull.Context is null ? "For Dapper, from " + changes.Settings["Connection"] : pull.Context)} ({pull.Folder}): {Tables(pull.Tables)}");
        foreach (var note in pull.Notes) output.WriteLine(note);
        if (pull.Available.Count > 0)
            output.WriteLine($"Not pulled: {Tables(pull.Available.Take(10))}{(pull.Available.Count > 10 ? $" and {pull.Available.Count - 10} more" : "")}. izzy database pull{(changes.Settings["Connection"] is { } pulledFrom && pulledFrom != Database.DefaultName ? " --connection " + pulledFrom : "")} --table <name> adds one.");
        foreach (var b in pull.Behind)
        {
            foreach (var a in b.Added) output.WriteLine($"{b.Model}.{a} is new, and {b.Model}'s pages don't show it.");
            foreach (var (property, uses) in b.Removed)
                output.WriteLine(uses.Count == 0
                    ? $"{b.Model}.{property} is gone."
                    : $"{b.Model}.{property} is gone, and {b.Model}'s pages use it (the build fails there): {string.Join(", ", uses.Select(u => $"{u.Path}:{u.Line}"))}.");
            output.WriteLine($"izzy add crud {b.Model} --diff shows the pages made again; --overwrite writes them.");
        }
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        if (write && !nothing && pull.Behind.Count == 0)
            output.WriteLine($"Your own code goes in partial classes beside them, which pull never touches. izzy add crud <Model> makes pages for one, such as izzy add crud {pull.Classes.Values.FirstOrDefault() ?? "Customer"}.");
        return 0;
    }

    // izzy database (and database check): the provider, the context, the connection (password masked) and the
    // settings as JSON Schema; database check opens the connection and compares the migrations.
    int DescribeDatabase(Args args)
    {
        Words(args, 2, "izzy database [show] [--connection <Name>] [--project <path>] [--json], or izzy database check [--connection <Name>] [--timeout <seconds>] [--project <path>] [--json]");
        var json = args.Switch("json");
        var check = args.Switch("check");
        var named = ConnectionOption(args);
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var timeout = TimeSpan.FromSeconds(15);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var s) && s is > 0 and <= 300 ? TimeSpan.FromSeconds(s) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        var project = AppProject();
        var state = Database.Read(project, userSecrets, connectionName: named);
        NoConnection(state);
        var registration = state.Registration;
        var connections = Database.Connections(state);
        var own = state.Own;
        var folder = own.Count > 0 ? own[0].Path[..Math.Max(0, own[0].Path.LastIndexOf('/'))] : null;
        var package = state.Provider is { } p ? state.Packages.FirstOrDefault(kv => kv.Key.Equals(Database.PackageOf(p), StringComparison.OrdinalIgnoreCase)) : default;
        var tested = check ? Database.Check(state, timeout) : null;
        // Whether the models have changes no migration has. That takes a build, so only of an app that's restored
        // already: a check of a new app doesn't start by downloading its packages.
        if (tested is not null && (bool)tested["ok"]! && registration is not null && own.Count > 0)
        {
            var (changed, why) = File.Exists(Path.Combine(project.Directory!, project.Host, "obj", "project.assets.json"))
                ? Database.ModelChanges(state) : (null, $"{project.Name} hasn't been restored yet (dotnet restore).");
            tested["migrations"]!["modelChanges"] = changed;
            tested["migrations"]!["modelChangesNote"] = changed == true ? Database.ModelChangesLine(state) : why;
        }
        var values = state.Provider is { } pr && state.Connection is { } cs ? Database.TryValues(pr, cs) : null;
        if (json)
        {
            var described = new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host, ["client"] = project.Client },
                ["provider"] = state.Provider,
                ["context"] = registration is null ? null : new JsonObject
                {
                    ["name"] = registration.Context, ["path"] = registration.Path, ["line"] = registration.Line, ["call"] = registration.Call, ["method"] = registration.Method,
                },
                ["package"] = package.Key is null ? null : new JsonObject { ["id"] = package.Key, ["version"] = package.Value },
                ["main"] = !state.Named,
                ["connection"] = new JsonObject
                {
                    ["name"] = state.ConnectionName,
                    ["value"] = state.Connection is null || state.Provider is null ? null : Database.Masked(state.Provider, state.Connection),
                    ["source"] = state.Source,
                    ["environment"] = state.Environment,
                    ["fields"] = values,
                },
                ["userSecrets"] = new JsonObject { ["id"] = state.UserSecretsId, ["path"] = state.SecretsPath, ["exists"] = state.SecretsPath is { } sp && File.Exists(sp) },
                ["migrations"] = new JsonObject
                {
                    ["folder"] = folder,
                    ["ids"] = new JsonArray([.. own.Select(m => (JsonNode)m.Id)]),
                    ["provider"] = state.MigrationsProvider,
                    ["fromStarter"] = own.Count == 1 && own[0].Id == "00000000000000_CreateIdentitySchema",
                },
                ["settings"] = Database.Schema(state),
                ["connections"] = new JsonArray([.. connections.Select(c => (JsonNode)new JsonObject
                {
                    ["name"] = c.Name, ["main"] = c.Main, ["provider"] = c.Provider, ["context"] = c.Context, ["value"] = c.Value, ["source"] = c.Source,
                })]),
                ["warnings"] = new JsonArray([.. state.Warnings.Select(w => (JsonNode)w)]),
                ["warningsDetail"] = WarningDetails.Of(state.Warnings),
            };
            if (tested is not null) described["check"] = tested;
            Print(described);
            return tested is not null && !(bool)tested["ok"]! ? 1 : 0;
        }
        output.WriteLine($"{project.Name} ({project.Host}{project.Name}.csproj)");
        string Row(string title, string value) => $"  {title,-12}{value}";
        output.WriteLine(Row("Database", state.Provider is null ? "(none)" : Database.Title(state.Provider) + (package.Key is null ? "" : $": {package.Key} {package.Value}")));
        output.WriteLine(Row("Context", registration is null ? state.Named ? $"(none yet: izzy database pull --connection {state.ConnectionName} makes one)" : "(none registered)" : $"{registration.Context}, registered in {registration.Path}:{registration.Line}"));
        output.WriteLine(Row("Connection", state.Connection is null || state.Provider is null ? $"{state.ConnectionName}: (none)" : $"{state.ConnectionName}, from {state.Source}: {Database.Masked(state.Provider, state.Connection)}"));
        if (!state.Named) output.WriteLine(Row("Migrations", own.Count == 0 ? "(none)" : $"{own.Count} in {folder}: {string.Join(", ", own.Select(m => m.Id))}"));
        // The app's other connections, each a database to pull from.
        var others = connections.Where(c => !c.Name.Equals(state.ConnectionName, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var (c, i) in others.Select((c, i) => (c, i)))
            output.WriteLine(Row(i == 0 ? "Others" : "", $"{c.Name}: {(c.Provider is null ? "provider unknown" : Database.Title(c.Provider))}{(c.Context is null ? "" : $", {c.Context}")}"
                + (c.Value is null ? "" : $", from {c.Source}: {c.Value}")));
        if (tested is not null)
        {
            if ((bool)tested["ok"]!)
            {
                var pending = tested["migrations"]!["pending"]!.AsArray();
                output.WriteLine(Row("Check", $"connected ({state.Provider switch { "sqlite" => "SQLite", "sqlserver" => "SQL Server", _ => "PostgreSQL" }} {(string?)tested["serverVersion"]})"
                    + (state.Named ? "" : pending.Count == 0 ? ", migrations applied" : $", {pending.Count} {(pending.Count == 1 ? "migration" : "migrations")} to apply: {Database.UpdateLine(state)}")));
                if ((string?)tested["migrations"]!["modelChangesNote"] is { } note)
                    output.WriteLine(Row("Models", (bool?)tested["migrations"]!["modelChanges"] == true ? note : $"not compared with the migrations: {note}"));
            }
            else
            {
                var e = tested["error"]!;
                output.WriteLine(Row("Check", $"failed ({(string)e["kind"]!}{((string?)e["field"] is { } f ? ", " + f : "")}): {(string)e["message"]!}"));
            }
        }
        output.WriteLine();
        output.WriteLine(state.Named
            ? $"izzy database set --connection {state.ConnectionName} --<setting> <value> changes it; izzy database check --connection {state.ConnectionName} tests it."
            : state.Registration is null
            ? "izzy database add --provider sqlite|sqlserver|postgres adds one."
            : "izzy database set --<setting> <value> changes it, such as izzy database set --provider postgres --host localhost; izzy database check tests the connection. izzy database add --connection <Name> adds another database to pull from.");
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        return tested is not null && !(bool)tested["ok"]! ? 1 : 0;
    }
}
