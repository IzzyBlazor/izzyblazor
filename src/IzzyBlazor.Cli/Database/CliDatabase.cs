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
            throw new UsageException($"{manifest.Name} keeps its data in SQLite: its queries, sample data and migrations are written for it, so it takes no --database. izzy new starter blazor --database sqlserver (or postgres) starts an app on another, and izzy database set moves an app without migrations of its own.");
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
            ? "izzy database add [--provider sqlite|sqlserver|postgres] [--<setting> <value> ...] [--connection-string \"<string>\"] (izzy database lists the settings)"
            : "izzy database set [--provider sqlite|sqlserver|postgres] [--<setting> <value> ...] [--connection-string \"<string>\"] (izzy database lists the settings)";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        var provider = args.Take("provider");
        var connection = args.Take("connection-string");
        var force = args.Switch("force");
        var fromStdin = args.Switch("password-stdin");
        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (option, value) in args.Options)
        {
            var field = Database.Fields.FirstOrDefault(f => f.Option == option || f.Name.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException($"The database has no setting --{option}. Settings: --provider, --connection-string, {string.Join(", ", Database.Fields.Select(f => "--" + f.Option))}, --password-stdin.");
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
        var state = Database.Read(project, userSecrets);
        var change = Database.Set(state, add, provider, connection, given, force, StarterFile);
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
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && !secretChanges)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: the app's database is {Database.Title(change.Provider)} with this connection.");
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
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        if (secretChanges) output.WriteLine(change.WritesSecret ? $"Put {key} in the user secrets of {project.Name} ({change.SecretsPath})" : $"Took {key} out of the user secrets of {project.Name}");
        output.WriteLine($"{Database.Title(change.Provider)}: {change.Masked}");
        foreach (var note in change.Notes) output.WriteLine(note);
        output.WriteLine("izzy database check tests the connection.");
        return 0;
    }

    // izzy database tables: what's in the database, as database pull would read it.
    int DatabaseTables(Args args)
    {
        Words(args, 2, "izzy database tables [--schema <schema> ...] [--timeout <seconds>] [--project <path>] [--json]");
        var json = args.Switch("json");
        var schemas = new List<string>();
        while (args.Take("schema") is { } s) schemas.Add(s);
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var timeout = TimeSpan.FromSeconds(30);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var t) && t is > 0 and <= 300 ? TimeSpan.FromSeconds(t) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        var project = AppProject();
        var state = Database.Read(project, userSecrets);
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
            Print(answer);
            return ok ? 0 : 1;
        }
        if (!ok)
        {
            var e = read["error"]!;
            error.WriteLine($"izzy couldn't read the database ({(string)e["kind"]!}{((string?)e["field"] is { } f ? ", " + f : "")}): {(string)e["message"]!}");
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
        output.WriteLine("izzy database tables --json gives each table's columns. izzy database pull --table <name> makes models of the tables you pick (Pro).");
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        return 0;
    }

    // izzy database pull (Pro): models and a context for the tables picked, kept in step with the database.
    int DatabasePull(Args args)
    {
        const string usage = "izzy database pull [--table <name> ...] [--all] [--remove <name> ...] [--schema <schema> ...] [--context <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]";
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
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        if (all && add.Count > 0) throw new UsageException("--all pulls every table it can, so it takes no --table.");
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
        var state = Database.Read(project, userSecrets);
        if (state.Provider is null || state.Registration is null) throw new UsageException("The app has no database: izzy database add adds one, on the database to pull from.");
        var pull = Database.Pull(state, new Database.PullRequest { Add = add, Remove = remove, All = all, Schemas = schemas, Context = context, Timeout = timeout }, out var failed);
        if (pull is null)
        {
            var e = failed!["error"]!;
            if (flags.Json) Print(failed);
            else error.WriteLine($"izzy couldn't read the database ({(string)e["kind"]!}{((string?)e["field"] is { } f ? ", " + f : "")}): {(string)e["message"]!}");
            return 1;
        }
        var changes = pull.Changeset;
        Expect(changes);
        var blocked = changes.Conflicts.Count > 0 && !flags.Overwrite;
        var write = !flags.DryRun && !blocked;
        var nothing = changes.Creates.Count == 0 && changes.Inserts.Count == 0 && changes.Deletes.Count == 0;
        var recordedSchemas = schemas.Count > 0 ? schemas
            : Database.PullRecords(project).FirstOrDefault(r => (string?)r["settings"]?["Context"] == pull.Context)?["settings"]?["Schemas"] is JsonArray rs ? [.. rs.Select(x => (string)x!)] : [];
        if (flags.Diff) _data.Write(ChangesetWriter.Diff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["ok"] = true;
            json["context"] = pull.Context;
            json["folder"] = project.Host + Database.PullFolder;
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
                + "Move your changes to a partial class beside them (Data/<Class>.cs) or to OnModelCreatingPartial, then pull again; --diff shows what pull would write, and --overwrite writes it over your changes.");
            return 2;
        }
        // A generated file written again is updated, not created.
        var existed = changes.Creates.Where(c => project.ReadFile(c.Path) is not null).Select(c => c.Path).ToHashSet();
        if (write && !nothing) ChangesetWriter.Apply(changes, project.Directory!, flags.Overwrite);
        // Recorded on every run that writes, so a table added or removed with no file to change is kept.
        if (!flags.DryRun) Database.RecordPull(project.Directory!, pull, recordedSchemas, Json);
        if (flags.Json) return 0;

        string Tables(IEnumerable<Database.PulledTable> list) => string.Join(", ", list);
        if (nothing) output.WriteLine($"Nothing to change: the models of {pull.Context} match the database.");
        else if (!write || !flags.Diff)
        {
            var would = write ? "" : "Would ";
            foreach (var c in changes.Creates) output.WriteLine($"{would}{(existed.Contains(c.Path) ? write ? "Updated" : "update" : write ? "Created" : "create")} {c.Path}");
            foreach (var path in changes.Inserts.Select(i => i.Path).Distinct()) output.WriteLine($"{would}{(write ? "Changed" : "change")} {path}");
            foreach (var path in changes.Deletes) output.WriteLine($"{would}{(write ? "Deleted" : "delete")} {path}");
        }
        output.WriteLine($"{pull.Context} ({project.Host}{Database.PullFolder}): {Tables(pull.Tables)}");
        foreach (var note in pull.Notes) output.WriteLine(note);
        if (pull.Available.Count > 0)
            output.WriteLine($"Not pulled: {Tables(pull.Available.Take(10))}{(pull.Available.Count > 10 ? $" and {pull.Available.Count - 10} more" : "")}. izzy database pull --table <name> adds one.");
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
        Words(args, 2, "izzy database [show] [--project <path>] [--json], or izzy database check [--timeout <seconds>] [--project <path>] [--json]");
        var json = args.Switch("json");
        var check = args.Switch("check");
        var timeoutText = args.Take("timeout");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var timeout = TimeSpan.FromSeconds(15);
        if (timeoutText is not null)
            timeout = int.TryParse(timeoutText, out var s) && s is > 0 and <= 300 ? TimeSpan.FromSeconds(s) : throw new UsageException($"--timeout is a number of seconds from 1 to 300, not \"{timeoutText}\".");
        var project = AppProject();
        var state = Database.Read(project, userSecrets);
        var registration = state.Registration;
        var own = state.Own;
        var folder = own.Count > 0 ? own[0].Path[..Math.Max(0, own[0].Path.LastIndexOf('/'))] : null;
        var package = state.Provider is { } p ? state.Packages.FirstOrDefault(kv => kv.Key.Equals(Database.PackageOf(p), StringComparison.OrdinalIgnoreCase)) : default;
        var tested = check ? Database.Check(state, timeout) : null;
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
                ["warnings"] = new JsonArray([.. state.Warnings.Select(w => (JsonNode)w)]),
            };
            if (tested is not null) described["check"] = tested;
            Print(described);
            return tested is not null && !(bool)tested["ok"]! ? 1 : 0;
        }
        output.WriteLine($"{project.Name} ({project.Host}{project.Name}.csproj)");
        string Row(string title, string value) => $"  {title,-12}{value}";
        output.WriteLine(Row("Database", state.Provider is null ? "(none)" : Database.Title(state.Provider) + (package.Key is null ? "" : $": {package.Key} {package.Value}")));
        output.WriteLine(Row("Context", registration is null ? "(none registered)" : $"{registration.Context}, registered in {registration.Path}:{registration.Line}"));
        output.WriteLine(Row("Connection", state.Connection is null || state.Provider is null ? $"{state.ConnectionName}: (none)" : $"{state.ConnectionName}, from {state.Source}: {Database.Masked(state.Provider, state.Connection)}"));
        output.WriteLine(Row("Migrations", own.Count == 0 ? "(none)" : $"{own.Count} in {folder}: {string.Join(", ", own.Select(m => m.Id))}"));
        if (tested is not null)
        {
            if ((bool)tested["ok"]!)
            {
                var pending = tested["migrations"]!["pending"]!.AsArray();
                output.WriteLine(Row("Check", $"connected ({state.Provider switch { "sqlite" => "SQLite", "sqlserver" => "SQL Server", _ => "PostgreSQL" }} {(string?)tested["serverVersion"]})"
                    + (pending.Count == 0 ? ", migrations applied" : $", {pending.Count} {(pending.Count == 1 ? "migration" : "migrations")} to apply: dotnet ef database update")));
            }
            else
            {
                var e = tested["error"]!;
                output.WriteLine(Row("Check", $"failed ({(string)e["kind"]!}{((string?)e["field"] is { } f ? ", " + f : "")}): {(string)e["message"]!}"));
            }
        }
        output.WriteLine();
        output.WriteLine(state.Registration is null
            ? "izzy database add --provider sqlite|sqlserver|postgres adds one."
            : "izzy database set --<setting> <value> changes it, such as izzy database set --provider postgres --host localhost; izzy database check tests the connection.");
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        return tested is not null && !(bool)tested["ok"]! ? 1 : 0;
    }
}
