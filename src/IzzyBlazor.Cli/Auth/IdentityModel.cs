using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// The app's ASP.NET Core Identity model, as its code has it: the user and role types, the key type
/// (string, as dotnet new writes it, or Guid, int and the like), whether Identity keeps roles, and the
/// accounts' tables with their schema and column names, read from the context's migration snapshot.
/// izzy user set writes those tables; add page users and policy add write the role type.
/// </summary>
sealed record IdentityModel
{
    /// <summary>The user class, as Program.cs names it (ApplicationUser).</summary>
    public required string UserType { get; init; }

    /// <summary>The role class as code that imports Microsoft.AspNetCore.Identity writes it: IdentityRole, IdentityRole&lt;Guid&gt; or the app's own.</summary>
    public required string RoleType { get; init; }

    /// <summary>The namespace of the app's own role class, or null for Identity's.</summary>
    public string? RoleNamespace { get; init; }

    /// <summary>The key's C# type: string, Guid, int, long…</summary>
    public required string Key { get; init; }

    /// <summary>Whether Identity keeps roles: .AddRoles&lt;…&gt;() or AddIdentity&lt;TUser, TRole&gt;.</summary>
    public bool HasRoles { get; init; }

    public required Table Users { get; init; }
    public Table? Roles { get; init; }
    public Table? UserRoles { get; init; }

    /// <summary>
    /// The accounts' columns beyond Identity's own (the user class's Created, Name…), which a new account fills as the
    /// app's Register page would: from the migration snapshot, else from the user class.
    /// </summary>
    public IReadOnlyList<Extra> UserExtras { get; init; } = [];

    /// <summary>
    /// A column of the accounts' table beyond Identity's own: its property, its C# type, whether it must have a value,
    /// whether the database gives it one (a default), and the user class's starting value (its initializer), if any.
    /// </summary>
    public sealed record Extra(string Property, string Type, bool Required, bool DatabaseDefault, string? Initializer, bool Shadow = false);

    /// <summary>Why izzy can't be sure of the tables, when it can't: the reason, for a refusal.</summary>
    public string? TablesUnknown { get; init; }

    /// <summary>A table: its schema (null for the default), its name, and the columns named other than their properties.</summary>
    public sealed record Table(string? Schema, string Name, IReadOnlyDictionary<string, string> Columns)
    {
        public string Column(string property) => Columns.GetValueOrDefault(property, property);
    }

    /// <summary>The role type as code at <paramref name="file"/>'s text can name it: by namespace when that file doesn't import it.</summary>
    public string RoleTypeFor(string text) =>
        RoleNamespace is null || Regex.IsMatch(text, $@"^\s*(?:global\s+)?using\s+{Regex.Escape(RoleNamespace)}\s*;", RegexOptions.Multiline) ? RoleType : RoleNamespace + "." + RoleType;

    static readonly string[] Numeric = ["int", "long", "short", "Int32", "Int64", "Int16"];

    /// <summary>Whether the database makes the key (an identity column) rather than the code.</summary>
    public bool KeyFromDatabase => Numeric.Contains(Key);

    /// <summary>The accounts' context, as Program.cs gives it to Identity's stores (AddEntityFrameworkStores), or null.</summary>
    public static string? ContextOf(string program) =>
        Regex.Match(program, @"AddEntityFrameworkStores<\s*(?:[\w.]+\.)?(?<c>\w+)\s*>") is { Success: true } m ? m.Groups["c"].Value : null;

    /// <summary>
    /// Reads the model from Program.cs's text and the app's sources. <paramref name="context"/> is the accounts'
    /// context (AddEntityFrameworkStores'), when known; <paramref name="provider"/> picks the snapshot when the app
    /// has one per database.
    /// </summary>
    public static IdentityModel Read(ProjectInfo project, string program, string? context, string? provider = null)
    {
        var userType = Regex.Match(program, @"\bAdd(?:IdentityCore|DefaultIdentity|Identity)<\s*(?<t>[\w.]+)") is { Success: true } u ? u.Groups["t"].Value.Split('.')[^1] : "ApplicationUser";
        var addIdentity = Regex.Match(program, @"\bAddIdentity<\s*[\w.]+\s*,\s*(?<r>[\w.]+(?:<[\w.]+>)?)\s*>");
        var addRoles = Regex.Match(program, @"\.AddRoles<\s*(?<r>[\w.]+(?:<[\w.]+>)?)\s*>\s*\(");
        var hasRoles = addRoles.Success || addIdentity.Success;

        // An app izzy new is making has nothing on disk yet: the starter's model.
        var sources = Crud.SourceFiles(project);

        // The context's own generic arguments: IdentityDbContext<TUser, TRole, TKey, …>, or <TUser> (string keys).
        string? contextRole = null, key = null;
        var userContextOnly = false;
        string? contextText = null;
        if (context is not null)
            foreach (var (_, text) in sources)
                if (Regex.Match(text, $@"\bclass\s+{Regex.Escape(context)}\b[^{{;]*?:\s*(?:[\w.]+\.)?(?<base>IdentityDbContext|IdentityUserContext)\b\s*(?:<(?<args>(?:[^<>]|<[^<>]*>)*)>)?") is { Success: true } m)
                {
                    contextText = text;
                    var args = Split(m.Groups["args"].Value);
                    userContextOnly = m.Groups["base"].Value == "IdentityUserContext";
                    if (userContextOnly) key = args.Count >= 2 ? args[1] : "string";
                    else if (args.Count >= 3) (contextRole, key) = (args[1], args[2]);
                    else key = "string";
                    break;
                }

        // The snapshot: the tables as the migrations made them.
        var snapshot = context is null ? null : Snapshot(sources, context, provider);
        var entities = snapshot is null ? [] : Entities(snapshot);
        var defaultSchema = snapshot is not null && Regex.Match(snapshot, @"\.HasDefaultSchema\(""(?<s>[^""]+)""\)") is { Success: true } ds ? ds.Groups["s"].Value : null;
        var userEntity = entities.FirstOrDefault(e => Last(e.Name) == userType);
        key ??= userEntity?.IdType ?? UserClassKey(sources, userType) ?? "string";
        key = key.Replace("System.", "", StringComparison.Ordinal);

        var roleType = (addRoles.Success ? addRoles.Groups["r"].Value : addIdentity.Success ? addIdentity.Groups["r"].Value : contextRole)
            ?? (key == "string" ? "IdentityRole" : $"IdentityRole<{key}>");
        var roleName = Last(roleType);
        string? roleNamespace = null;
        if (!roleName.StartsWith("IdentityRole", StringComparison.Ordinal))
        {
            roleType = roleType.Split('.')[^1];
            roleNamespace = sources.Select(s => s.Text).Where(t => Regex.IsMatch(t, $@"\bclass\s+{Regex.Escape(roleType)}\b"))
                .Select(t => Regex.Match(t, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline)).FirstOrDefault(n => n.Success)?.Groups["n"].Value;
        }

        Table Of(Entity? e, string fallback) => e is null ? new(null, fallback, new Dictionary<string, string>())
            : new(e.Schema ?? defaultSchema, e.Table ?? fallback, e.Columns);
        string? unknown = null;
        if (snapshot is null)
        {
            // Without migrations, the defaults, unless the code renames them.
            var renamed = contextText is not null && Regex.IsMatch(contextText, @"\.ToTable\s*\(|\bHasDefaultSchema\s*\(|\bHasColumnName\s*\(");
            var convention = Regex.IsMatch(program + (contextText ?? ""), @"\bUse(?:SnakeCase|LowerCase|UpperCase|UpperSnakeCase|CamelCase)NamingConvention\s*\(");
            if (renamed || convention)
                unknown = $"{context} names its tables or columns in code{(convention ? " (a naming convention)" : "")}, and has no migrations izzy can read them from";
        }
        return new IdentityModel
        {
            UserType = userType,
            RoleType = roleType,
            RoleNamespace = roleNamespace,
            Key = key,
            HasRoles = hasRoles,
            Users = Of(userEntity, "AspNetUsers"),
            Roles = userContextOnly ? null : Of(entities.FirstOrDefault(e => Last(e.Name) == roleName), "AspNetRoles"),
            UserRoles = userContextOnly ? null : Of(entities.FirstOrDefault(e => Last(e.Name) == "IdentityUserRole"), "AspNetUserRoles"),
            TablesUnknown = unknown,
            UserExtras = Extras(userEntity, sources, userType, snapshot is not null,
                project.ReadFile(project.Host + project.Name + ".csproj") is { } csproj && Regex.IsMatch(csproj, @"<Nullable>\s*(enable|annotations)\s*</Nullable>", RegexOptions.IgnoreCase)),
        };
    }

    // IdentityUser's own properties, which izzy user add fills itself or leaves empty, as UserManager does.
    static readonly HashSet<string> IdentityOwn = ["Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail", "EmailConfirmed", "PasswordHash",
        "SecurityStamp", "ConcurrencyStamp", "PhoneNumber", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnd", "LockoutEnabled", "AccessFailedCount"];

    static readonly string[] Scalars = ["string", "bool", "int", "long", "short", "byte", "decimal", "double", "float", "DateTime", "DateTimeOffset",
        "DateOnly", "TimeOnly", "TimeSpan", "Guid"];

    // The user's columns beyond Identity's: the snapshot's (what the table has), else the class's scalar properties
    // (an app without migrations); each with the class's initializer, the value Register's new TUser() starts with.
    static List<Extra> Extras(Entity? entity, List<(string Path, string Text)> sources, string userType, bool hasSnapshot, bool nullable)
    {
        var properties = ClassProperties(sources, userType, nullable);
        var extras = new List<Extra>();
        if (hasSnapshot)
        {
            if (entity is null) return extras;
            foreach (var (name, type, chain) in entity.Properties)
            {
                if (IdentityOwn.Contains(name)) continue;
                var t = type.Replace("System.", "", StringComparison.Ordinal);
                var required = chain.Contains(".IsRequired()", StringComparison.Ordinal) || (!t.EndsWith('?') && t is not ("string" or "byte[]"));
                var databaseDefault = Regex.IsMatch(chain, @"\.(HasDefaultValue|HasDefaultValueSql|HasComputedColumnSql|ValueGeneratedOnAdd)\b");
                // A shadow property (EF Core keeps it out of the class, such as a foreign key): nothing says its value.
                var shadow = !properties.ContainsKey(name) && !sources.Any(s => Regex.IsMatch(s.Text, $@"\b{Regex.Escape(name)}\s*(\{{|=>)"));
                extras.Add(new Extra(name, t, required, databaseDefault, properties.GetValueOrDefault(name).Initializer, shadow));
            }
            return extras;
        }
        foreach (var (name, (type, required, initializer)) in properties)
            if (!IdentityOwn.Contains(name) && Scalars.Contains(type.TrimEnd('?').Replace("System.", "", StringComparison.Ordinal)))
                extras.Add(new Extra(name, type, required, false, initializer));
        return extras;
    }

    // The user class's auto-properties, through the app's own base classes: type, whether it must have a value
    // (a value type that isn't nullable, a string without ? where nullable reference types are on, or required),
    // and its initializer. Only the class's own body counts (not later classes in the file, nor nested ones), and
    // not a [NotMapped] property, which has no column.
    static Dictionary<string, (string Type, bool Required, string? Initializer)> ClassProperties(List<(string Path, string Text)> sources, string type, bool nullable)
    {
        var found = new Dictionary<string, (string, bool, string?)>(StringComparer.Ordinal);
        for (var depth = 0; depth < 5; depth++)
        {
            var start = sources.Select(s => Regex.Match(s.Text, $@"\bclass\s+{Regex.Escape(type)}\b[^{{;]*?(?::\s*(?<base>[\w.]+)(?:<[^{{]*>)?)?\s*\{{"))
                .FirstOrDefault(m => m.Success);
            if (start is null) break;
            var text = Body(start.Result("$'"));
            foreach (Match p in Regex.Matches(text,
                @"(?<attrs>(?:\[[^\]]*\]\s*)*)\bpublic\s+(?<req>required\s+)?(?:virtual\s+|override\s+)*(?<t>[\w.]+(?:<[^<>;]*>)?\??)\s+(?<p>\w+)\s*\{\s*get;\s*(?:set|init);\s*\}(?:\s*=\s*(?<i>[^;]+);)?"))
            {
                if (Regex.IsMatch(p.Groups["attrs"].Value, @"\bNotMapped\b")) continue;
                var t = p.Groups["t"].Value;
                var bare = t.TrimEnd('?').Replace("System.", "", StringComparison.Ordinal);
                var reference = bare is "string" or "byte[]" || !Scalars.Contains(bare);
                var required = p.Groups["req"].Success || !t.EndsWith('?') && (!reference || nullable);
                found.TryAdd(p.Groups["p"].Value, (t, required, p.Groups["i"].Success ? p.Groups["i"].Value.Trim() : null));
            }
            if (!start.Groups["base"].Success || Last(start.Groups["base"].Value) == "IdentityUser") break;
            type = Last(start.Groups["base"].Value);
        }
        return found;

        // The class's body, from after its opening brace to its closing one, nested types' bodies left out.
        static string Body(string after)
        {
            var body = new System.Text.StringBuilder();
            var depth = 1;
            var skipFrom = -1; // the depth a nested type's body opened at, while it's skipped
            var nested = new Regex(@"\b(?:class|record|struct|interface|enum)\s+\w+[^{;]*$");
            for (var i = 0; i < after.Length; i++)
            {
                var c = after[i];
                if (c == '{')
                {
                    if (skipFrom < 0 && depth == 1 && nested.IsMatch(after[Math.Max(0, i - 200)..i])) skipFrom = depth;
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) break;
                    if (skipFrom == depth) { skipFrom = -1; continue; }
                }
                if (skipFrom < 0) body.Append(c);
            }
            return body.ToString();
        }
    }

    sealed record Entity(string Name, string? Table, string? Schema, string? IdType, Dictionary<string, string> Columns)
    {
        /// <summary>The entity's properties as the snapshot has them: name, type and the rest of the line (IsRequired, defaults).</summary>
        public List<(string Name, string Type, string Chain)> Properties { get; init; } = [];
    }

    // The context's snapshot; with one per database, the provider's.
    static string? Snapshot(List<(string Path, string Text)> sources, string context, string? provider)
    {
        var all = sources.Where(s => Regex.IsMatch(s.Text, @":\s*ModelSnapshot\b") && Regex.IsMatch(s.Text, $@"\[DbContext\(typeof\((?:[\w.]+\.)?{Regex.Escape(context)}\)\)\]")).Select(s => s.Text).ToList();
        if (all.Count <= 1) return all.FirstOrDefault();
        static string Of(string text) => text.Contains("Npgsql", StringComparison.Ordinal) ? "postgres" : text.Contains("SqlServer", StringComparison.Ordinal) ? "sqlserver" : "sqlite";
        return all.FirstOrDefault(t => Of(t) == provider) ?? all[0];
    }

    // Each entity's first block that names its table: the table, schema, the Id's type and renamed columns.
    static List<Entity> Entities(string snapshot)
    {
        var starts = Regex.Matches(snapshot, @"modelBuilder\.Entity\(""(?<n>[^""]+)"",\s*b\s*=>").ToList();
        var list = new List<Entity>();
        for (var i = 0; i < starts.Count; i++)
        {
            var body = snapshot[starts[i].Index..(i + 1 < starts.Count ? starts[i + 1].Index : snapshot.Length)];
            if (Regex.Match(body, @"\bb\.ToTable\(""(?<t>[^""]+)""(?:\s*,\s*(?:\(string\)null|""(?<s>[^""]+)""))?") is not { Success: true } table) continue;
            var columns = new Dictionary<string, string>(StringComparer.Ordinal);
            var properties = new List<(string, string, string)>();
            string? idType = null;
            foreach (Match p in Regex.Matches(body, @"\bb\.Property<(?<type>[^>]+)>\(""(?<p>\w+)""\)(?<chain>[^;]*);"))
            {
                properties.Add((p.Groups["p"].Value, p.Groups["type"].Value, p.Groups["chain"].Value));
                if (p.Groups["p"].Value == "Id") idType = p.Groups["type"].Value.TrimEnd('?');
                if (Regex.Match(p.Groups["chain"].Value, @"\.HasColumnName\(""(?<c>[^""]+)""\)") is { Success: true } c) columns[p.Groups["p"].Value] = c.Groups["c"].Value;
            }
            list.Add(new Entity(starts[i].Groups["n"].Value, table.Groups["t"].Value, table.Groups["s"].Success ? table.Groups["s"].Value : null, idType, columns) { Properties = properties });
        }
        return list;
    }

    // The key of the user class's IdentityUser<TKey>, through the app's own base classes.
    static string? UserClassKey(List<(string Path, string Text)> sources, string type)
    {
        for (var depth = 0; depth < 5; depth++)
        {
            var found = sources.Select(s => Regex.Match(s.Text, $@"\bclass\s+{Regex.Escape(type)}\b[^{{;]*?:\s*(?<base>[\w.]+)(?:<(?<k>[\w.]+)>)?")).FirstOrDefault(m => m.Success);
            if (found is null) return null;
            var name = Last(found.Groups["base"].Value);
            if (name == "IdentityUser") return found.Groups["k"].Success ? found.Groups["k"].Value : "string";
            type = name;
        }
        return null;
    }

    // A type's name without its namespace or generic arguments.
    static string Last(string type) => type.Split('<')[0].Split('.')[^1];

    // Generic arguments split at the top level's commas.
    static List<string> Split(string args)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == '<') depth++;
            else if (args[i] == '>') depth--;
            else if (args[i] == ',' && depth == 0) { parts.Add(args[start..i].Trim()); start = i + 1; }
        }
        if (args.Trim().Length > 0) parts.Add(args[start..].Trim());
        return parts;
    }
}
