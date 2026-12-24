using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page audit-log (Pro): the audit log. The catalog's audit-log item is the capture (Auditing/), the log's
/// pages and a record's History section; this writes what depends on the app: the ViewAudit policy, the log's
/// DbSet in the app's main context (Identity's, else the first Program.cs registers), Program.cs's lines (the
/// interceptor on every context, the Audit service, the login manager that records logins, the CSV export's
/// endpoint), [Audited] on the models crud made pages for, and the nav link.
/// </summary>
static class AppAuditLog
{
    /// <summary>The policy the pages ask for.</summary>
    public const string Policy = "ViewAudit";

    /// <summary>Where the log is, from the server project's folder, and its address.</summary>
    public const string Page = "Components/Pages/Admin/AuditLog.razor", Route = "admin/audit";

    const string Admin = "Admin";

    /// <summary>What add page audit-log does: the changeset, what to tell the person, and the item's own files (for .izzy/items.json).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles, string Context);

    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item)
    {
        if (!auth.Individual && !auth.Entra && !auth.Oidc)
            throw new UsageException($"{project.Name} doesn't log people in, so the audit log couldn't say who did anything. izzy auth add individual adds accounts first.");
        var policies = AppPolicies.Read(project);
        if (policies.RoleList || policies.RoleConstants.Count > 0)
            throw new UsageException($"{policies.Path} keeps the app's roles and who has them (the CRM kit's), and the CRM kit has its own audit log (Settings, Audit log).");

        var programCs = project.Host + "Program.cs";
        var notes = new List<string>();
        var warnings = new List<string>();
        var originals = new Dictionary<string, string?>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t;
            if (!originals.ContainsKey(path)) originals[path] = project.ReadFile(path);
            return originals[path];
        }
        void Write(string path, string text)
        {
            Text(path);
            texts[path] = text;
        }
        var overlay = project with { ReadFile = path => Text(path) };

        var program = Text(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't add the audit log.");
        // The contexts Program.cs registers, in order; the log's is Identity's, else the first.
        var contexts = Regex.Matches(program, @"\bAddDbContext(?:Factory|Pool|PooledFactory)?<\s*(?:[\w.]+\.)?(?<c>\w+)\s*>").Select(m => m.Groups["c"].Value).Distinct().ToList();
        if (contexts.Count == 0)
            throw new UsageException($"{project.Name} has no database for the log to keep its entries in: izzy database add sets one up.");
        var main = IdentityModel.ContextOf(program) is { } identity && contexts.Contains(identity) ? identity : contexts[0];
        var sources = Crud.SourceFiles(project);
        var (contextFile, contextNamespace) = ContextFile(sources, main)
            ?? throw new UsageException($"izzy couldn't find the class {main} (the DbContext Program.cs registers) in {project.Name}'s files.");
        var contextText = Text(contextFile)!;
        if (!Regex.IsMatch(contextText, @"DbSet<\s*(?:[\w.]+\.)?AuditEvent\s*>"))
            Write(contextFile, WithMembers(contextText, main, [("The audit log (Auditing/AuditEvent.cs).", "public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();")], project.RootNamespace + ".Auditing")
                ?? throw new UsageException($"izzy couldn't add the log's table to {contextFile}: add public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>(); to {main} (using {project.RootNamespace}.Auditing;), then run izzy again."));

        // The policy the pages ask for: the Admin role. One the app has already is kept as it is.
        if (policies.Find(Policy) is null)
        {
            var change = AppPolicies.Add(policies, auth, Policy, [Admin], false, [], "See the audit log.");
            foreach (var insert in change.Changeset.Inserts)
            {
                var text = Text(insert.Path)!;
                Write(insert.Path, text[..insert.Offset] + insert.Text + text[(insert.Offset + insert.Length)..]);
            }
            foreach (var create in change.Changeset.Creates)
            {
                originals[create.Path] = null;
                texts[create.Path] = create.Text!;
            }
            warnings.AddRange(change.Changeset.Warnings);
        }
        policies = AppPolicies.Read(overlay);
        // The roles file of the Users page, when it's there: it lists Admin already.
        var rolesPath = AppUsers.RolesPath(policies.Path);
        if (Text(rolesPath) is { } roles && AppUsers.WithRoles(roles, [Admin]) is { } withAdmin && withAdmin != roles) Write(rolesPath, withAdmin);

        // Program.cs: the interceptor on every context, the service, and the login manager that records logins.
        program = Text(programCs)!;
        var before = program;
        // The log's database is SQLite as far as Program.cs says: its search needs SqliteText.
        var sqlite = program.Contains("UseSqlite(", StringComparison.Ordinal);
        if (auth.Individual) program = AppPolicies.AddIdentityRoles(project, program, programCs, warnings);
        if (!program.Contains("AddSingleton<AuditInterceptor>", StringComparison.Ordinal))
        {
            List<string> lines =
            [
                "// The audit log (Auditing/, izzy add page audit-log): each [Audited] record's changes as they're saved, on every context.",
                "builder.Services.AddHttpContextAccessor();",
                "builder.Services.AddSingleton<AuditInterceptor>();",
                "builder.Services.AddScoped<Audit>();",
            ];
            lines.AddRange(contexts.Select(Intercept));
            if (sqlite)
                lines.AddRange(["// SQLite's lower() knows only A to Z: this has searches find É by é too (Auditing/SqliteText.cs).", $"builder.Services.ConfigureDbContext<{main}>(options => options.AddInterceptors(new SqliteText()));"]);
            program = Auth.Code.BeforeBuild(program, lines, programCs);
        }
        else
            foreach (var c in contexts.Where(c => !Regex.IsMatch(program, $@"ConfigureDbContext<\s*(?:[\w.]+\.)?{c}\s*>")))
                warnings.Add($"{programCs} doesn't add the audit log's interceptor to {c}: add {Intercept(c)} or its records' changes aren't logged.");
        if (auth.Individual)
        {
            var signIn = Regex.Match(program, @"\.AddSignInManager(?:<\s*(?<t>[\w.]+)\s*>)?\(\)");
            if (signIn.Success && !signIn.Groups["t"].Success)
                program = program[..signIn.Index] + ".AddSignInManager<AuditingSignInManager>()" + program[(signIn.Index + signIn.Length)..];
            else if (signIn.Success && signIn.Groups["t"].Value.Split('.')[^1] != "AuditingSignInManager")
                warnings.Add($"{programCs} has its own login manager ({signIn.Groups["t"].Value}), so izzy left it: logins aren't logged. Auditing/AuditingSignInManager.cs shows what to add to yours.");
            else if (!signIn.Success)
            {
                if (Auth.Code.Chain(program, "AddEntityFrameworkStores", [".AddSignInManager<AuditingSignInManager>()"]) is { } chained) program = chained;
                else warnings.Add($"{programCs} has no Identity chain for izzy to add .AddSignInManager<AuditingSignInManager>() to: add it, or logins aren't logged.");
            }
        }
        if (!program.Contains("MapAuditLogExport", StringComparison.Ordinal))
            program = Auth.Code.BeforeRun(program, ["// The audit log as a CSV file, for its Export CSV (Auditing/AuditExport.cs).", "app.MapAuditLogExport();"], programCs);
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".Auditing"]));

        // [Audited] on the models crud made pages for, linked to their record pages.
        var audited = AuditModels(project, sources, Text, Write, notes);

        // The nav link, for those with the policy.
        var menu = Pages.Nav(project);
        var (navFile, nav) = menu;
        nav = nav is null ? null : Text(navFile);
        if (nav is null)
            notes.Add(Pages.NoMenuNote(project, navFile, Route, Policy));
        else if (!Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(Route)}""", RegexOptions.IgnoreCase))
        {
            var policy = policies.Find(Policy)!;
            var attribute = AppPolicies.NavAttribute(new AppPolicies.Access("Policy", policy), policies, navFile);
            if (AppPolicies.WithoutNavPolicy(project) is { } old)
            {
                attribute = "";
                warnings.Add(AppPolicies.NavPolicyLeftOff(old, Policy, Route));
            }
            if (AppUsers.NavLink(nav, menu.Anchor, Route, "Lucide.RotateCcwClock", "Audit log", attribute) is { } linked) Write(navFile, linked);
            else notes.Add($"izzy couldn't find where {navFile}'s links end, so no link was added: link to /{Route} with Policy=\"@Policies.{Policy}\".");
        }

        // The item's own files, with the app's names.
        var model = auth.Individual ? IdentityModel.Read(project, program, IdentityModel.ContextOf(program)) : null;
        var userType = model?.UserType ?? "IdentityUser";
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["ContextType"] = main,
            ["ContextNamespace"] = contextNamespace,
            ["SecurityNamespace"] = policies.Namespace,
            ["UserType"] = userType,
            ["UserNamespace"] = userType == "IdentityUser" ? "Microsoft.AspNetCore.Identity" : AppUsers.Namespace(project, userType) ?? project.RootNamespace + ".Data",
        };
        var facts = new Dictionary<string, object>(project.Facts) { ["Individual"] = auth.Individual, ["HasClient"] = project.Client is { Length: > 0 }, ["Sqlite"] = sqlite, ["HeaderCrumbs"] = AppUsers.HeaderCrumbs(overlay) };
        var generated = Generator.Generate(item, new Dictionary<string, string>(), project with { Tokens = tokens, Facts = facts });

        foreach (var kept in generated.Conflicts) notes.Add($"{kept} is there already, with your changes: izzy kept it.");
        var creates = generated.Creates.Where(c => project.ReadFile(c.Path) is null).ToList();
        var inserts = new List<TextInsert>(generated.Inserts);
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }

        notes.Add($"The log is a new table in {main}'s database: make it with {Database.Ef(project, "migrations add AuditLog", main, contexts.Count > 1 ? true : null)}, then {Database.Update(project, main, contexts.Count > 1 ? true : null)}. It's at /{Route}, for the Admin role (Policies.{Policy}).");
        if (audited.Count > 0)
            notes.Add($"Changes to {string.Join(", ", audited)} are logged. Put [Audited] on another model to log its changes too.");
        else
            notes.Add("No model is logged yet: put [Audited(nameof(Name))] on a model (Auditing/Audited.cs) to log its changes. izzy add crud puts it on the models it makes pages for.");
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = generated.Packages, Conflicts = [],
            Warnings = [.. warnings, .. generated.Warnings],
        }, notes, [.. generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Distinct().Order(StringComparer.Ordinal)], main);
    }

    // The file a context's class is in, and its namespace.
    internal static (string File, string Namespace)? ContextFile(IReadOnlyList<(string Path, string Text)> sources, string context)
    {
        foreach (var (path, text) in sources)
        {
            var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
            if (root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == context && c.BaseList is not null) is not { } type) continue;
            var ns = type.FirstAncestorOrSelf<BaseNamespaceDeclarationSyntax>()?.Name.ToString() ?? "";
            return (path, ns);
        }
        return null;
    }

    /// <summary>
    /// The context with <paramref name="members"/> (each a summary and a declaration, such as a DbSet) last in its
    /// class, and <paramref name="ns"/> imported; null when its class can't take them.
    /// </summary>
    internal static string? WithMembers(string text, string context, IReadOnlyList<(string Summary, string Declaration)> members, string ns)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == context) is not { OpenBraceToken.IsMissing: false } type) return null;
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lineStart = text.LastIndexOf('\n', Math.Max(0, type.SpanStart - 1)) + 1;
        var indent = Regex.Match(text[lineStart..], @"^[ \t]*").Value + "    ";
        var member = string.Concat(members.Select(m => $"{indent}/// <summary>{m.Summary}</summary>{nl}{indent}{m.Declaration}{nl}"));
        // Before the closing brace's line, after a blank line when the class has members.
        var close = type.CloseBraceToken.SpanStart;
        var closeLine = text.LastIndexOf('\n', Math.Max(0, close - 1)) + 1;
        var at = text[closeLine..close].Trim().Length == 0 ? closeLine : close;
        // A class closed on its own line (as dotnet new writes it): the member goes on the lines before; { } on one line opens up.
        var insert = at == closeLine
            ? (type.Members.Count > 0 ? nl : "") + member
            : nl + member + indent[..^4];
        text = text.Insert(at, insert);
        return Auth.Code.Usings(text, [ns]);
    }

    /// <summary>Whether the app has the audit log (izzy add page audit-log): its events' file is there (the server's).</summary>
    public static bool In(ProjectInfo project) => project.ReadFile(project.Host + "Auditing/AuditEvent.cs") is not null;

    /// <summary>
    /// izzy add crud in an app with the audit log, over a context the log doesn't watch yet (one pulled or added after
    /// it, such as a second connection's): the line that adds the interceptor to it, after the log's others in
    /// Program.cs. Null when the context has it already; with no line of the log's to go after, a note says what to add.
    /// </summary>
    public static TextInsert? InterceptOne(ProjectInfo project, string context, List<string> notes)
    {
        var programCs = project.Host + "Program.cs";
        if (project.ReadFile(programCs) is not { } program || Regex.IsMatch(program, $@"ConfigureDbContext<\s*(?:[\w.]+\.)?{Regex.Escape(context)}\s*>")) return null;
        var line = Intercept(context);
        var last = Regex.Matches(program, @"^[ \t]*builder\.Services\.ConfigureDbContext<[^\n]*AuditInterceptor[^\n]*$", RegexOptions.Multiline).LastOrDefault();
        if (last is null)
        {
            notes.Add($"{programCs} doesn't add the audit log's interceptor to {context}: add {line} or its records' changes aren't logged.");
            return null;
        }
        var newline = program.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return new TextInsert(programCs, last.Index + last.Length, newline + line, Inserts.Hash(program));
    }

    static string Intercept(string context) => $"builder.Services.ConfigureDbContext<{context}>((services, options) => options.AddInterceptors(services.GetRequiredService<AuditInterceptor>()));";

    /// <summary>What a details page puts at its end to show a record's history (RecordHistory, K7).</summary>
    public static string HistoryLine(string model) => $"<RecordHistory Type=\"{model}\" Id=\"@FormattableString.Invariant($\"{{Id}}\")\" />";

    /// <summary>
    /// izzy add crud in an app with the audit log: [Audited] on the model it makes pages for, linked to its record page
    /// (null when it has none). The file it writes and its text (the model's, or a pulled model's partial), or null
    /// when the model has the attribute already or it couldn't be put on (then a note says so).
    /// </summary>
    public static (string Path, string Text)? AuditOne(ProjectInfo project, string model, string? page, List<string> notes)
    {
        if (project.ListFiles is null && (project.Directory is not { } root || !Directory.Exists(root))) return null;
        ModelInfo info;
        try { info = ModelReader.Read(ModelReader.Parse(Crud.SourceFiles(project)), model, nullableEnabled: false); }
        catch (UsageException) { return null; }
        (string Path, string Text)? change = null;
        Audit(project, info, page, project.ReadFile, (p, t) => change = (p, t), notes);
        return change;
    }

    // [Audited] on each model a crud set made pages for (.izzy/items.json), named as its pages name it and linked to
    // its record page (Pages mode); the models' names, for the note. A record page made before the log gets a note
    // with the line that shows its history (generators run once).
    static List<string> AuditModels(ProjectInfo project, IReadOnlyList<(string Path, string Text)> sources, Func<string, string?> text, Action<string, string> write, List<string> notes)
    {
        var done = new List<string>();
        if (project.ReadFile(".izzy/items.json") is not { } record || JsonNode.Parse(record)?["items"] is not JsonArray items) return done;
        var sets = items.OfType<JsonObject>().Where(i => (string?)i["id"] == "crud" && i["settings"] is JsonObject)
            .Select(i => (JsonObject)i["settings"]!).GroupBy(s => (string?)s["Model"]).Where(g => g.Key is not null);
        var trees = ModelReader.Parse(sources);
        foreach (var set in sets)
        {
            ModelInfo info;
            try { info = ModelReader.Read(trees, set.Key!, nullableEnabled: false); }
            catch (UsageException) { continue; }
            // A record page: the Pages set's details, at its route.
            var details = set.Where(s => (string?)s["Mode"] == "Pages" && (string?)s["Part"] is null or "" or "Details"
                && ((string?)s["Actions"] ?? "View").Split(',').Contains("View") && !string.IsNullOrEmpty((string?)s["Route"])).ToList();
            if (Audit(project, info, (string?)details.FirstOrDefault()?["Route"], text, write, notes)) done.Add(info.Name);
            // A Dapper store made before the log writes without EF Core, so its changes aren't logged until it records them.
            var dapperStore = project.Host + $"Data/Dapper{info.Name}Store.cs";
            if (text(dapperStore) is { } store && !store.Contains("RecordChangeAsync", StringComparison.Ordinal))
                notes.Add($"{dapperStore} writes with Dapper, which the log doesn't see: inject Audit and call audit.RecordChangeAsync(\"{info.Key.Name}\", key, before, after) after each add, update and delete (before null for an add, after null for a delete), or its changes aren't logged.");
            // Its history goes on a record page in the server project, which reads the log; one in the .Client project can't.
            foreach (var s in details.Where(s => !"Http".Equals((string?)s["Store"], StringComparison.OrdinalIgnoreCase)))
            {
                var file = project.Host + ((string?)s["Folder"] is { Length: > 0 } folder ? folder.Replace('\\', '/').Trim('/') : "Components/Pages") + $"/{s["Name"]}/Details.razor";
                if (text(file) is { } page && !page.Contains("<RecordHistory", StringComparison.Ordinal))
                    notes.Add($"{file} was made before the audit log: put {HistoryLine(info.Name)} at its end, with @using {project.RootNamespace}.Components.Audit, to show each {Crud.Kebab(info.Name).Replace('-', ' ')}'s history.");
            }
        }
        return done;
    }

    // [Audited] on one model, linked to its record page (null when it has none): true when it has it, already or now.
    static bool Audit(ProjectInfo project, ModelInfo info, string? page, Func<string, string?> text, Action<string, string> write, List<string> notes)
    {
        if (text(info.File) is not { } file || Regex.IsMatch(file, @"\[\s*(?:[\w.]+\.)?Audited\b")) return true;
        var names = Crud.NameFields(info);
        var attribute = $"[Audited({string.Join(", ", names.Select(n => $"nameof({n})"))}{(page is null ? "" : (names.Count > 0 ? ", " : "") + $"Page = \"{page.TrimStart('/')}\"")})]";
        // A pulled model's file is izzy's to write again: the attribute goes on a partial of its own beside it.
        if (Regex.IsMatch(info.File, @"(^|/)Generated/"))
        {
            var partial = Regex.Replace(info.File, @"(^|/)Generated/[^/]+$", $"$1{info.Name}.Audited.cs");
            if (text(partial) is null)
                write(partial, $"using {project.RootNamespace}.Auditing;\n\nnamespace {info.Namespace};\n\n// Its changes go in the audit log (izzy add page audit-log).\n{attribute}\npublic partial class {info.Name};\n");
            return true;
        }
        if (WithAttribute(file, info.Name, attribute, project.RootNamespace + ".Auditing") is { } changed)
        {
            write(info.File, changed);
            return true;
        }
        notes.Add($"izzy couldn't put {attribute} on {info.Name} in {info.File}: add it by hand to log its changes.");
        return false;
    }

    // The attribute on the line before the class (after its other attributes), and its namespace imported.
    static string? WithAttribute(string text, string name, string attribute, string ns)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (root.DescendantNodes().OfType<TypeDeclarationSyntax>().FirstOrDefault(t => t.Identifier.Text == name) is not { } type) return null;
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var at = type.Modifiers.Count > 0 ? type.Modifiers[0].SpanStart : type.Keyword.SpanStart;
        var lineStart = text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
        var indent = Regex.Match(text[lineStart..], @"^[ \t]*").Value;
        return Auth.Code.Usings(text.Insert(lineStart, indent + attribute + nl), [ns]);
    }
}
