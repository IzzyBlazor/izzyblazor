using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace IzzyBlazor.Cli;

// izzy user, user add and user set: the accounts, a new one, and an account's confirmed email and roles, in the app's database.
sealed partial class Cli
{
    // izzy user: the accounts with their roles, and the roles user set --role takes.
    int ListUsers(Args args)
    {
        const string usage = "izzy user [list] [--project <path>] [--json]";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var json = args.Switch("json");
        NoSettings(args);
        var project = AppProject();
        var auth = Auth.Read(project, userSecrets);
        var (model, database, context) = AccountsModel(project, auth);
        var policies = AppPolicies.Read(project);
        var (connection, builder, failed) = Database.Connect(database, 15);
        if (failed is not null)
            throw new UsageException($"izzy couldn't open the accounts' database: {(string?)failed["error"]?["message"]} izzy database check tests the connection.");
        List<Accounts.Account> users;
        List<string> databaseRoles;
        using (connection!)
        {
            try
            {
                connection!.Open();
                (users, databaseRoles) = Accounts.List(connection, model, database.Provider ?? "sqlite");
            }
            catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or IOException)
            {
                throw AccountsFailed(project, database, builder!, context, e, "read the accounts");
            }
        }
        // The app's roles, then any the database has beside them (one added on the Roles page).
        var roles = RolesJson(policies);
        foreach (var r in databaseRoles.Where(r => !roles.Any(k => string.Equals((string?)k!["name"], r, StringComparison.OrdinalIgnoreCase))))
            roles.Add(new JsonObject { ["name"] = r, ["source"] = "database", ["path"] = null });
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["users"] = new JsonArray([.. users.Select(u => (JsonNode)new JsonObject
                {
                    ["id"] = u.Id, ["email"] = u.Email, ["confirmed"] = u.Confirmed, ["roles"] = new JsonArray([.. u.Roles.Select(r => (JsonNode)r)]),
                })]),
                ["roles"] = roles,
            });
            return 0;
        }
        if (users.Count == 0) output.WriteLine($"{project.Name} has no accounts yet.");
        foreach (var u in users)
            output.WriteLine($"  {u.Email,-32}{(u.Confirmed ? "confirmed" : "not confirmed"),-15}{string.Join(", ", u.Roles)}");
        output.WriteLine();
        output.WriteLine("izzy user set <email> --role <Role> gives one a role, --remove-role <Role> takes one away, and --confirm-email confirms its email.");
        return 0;
    }

    // The accounts' database and tables: the context Identity's stores use, and its tables as its migrations made them.
    (IdentityModel Model, Database.State Database, string? Context) AccountsModel(ProjectInfo project, Auth.State auth)
    {
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} logs people in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, which keeps people's accounts and roles: change them at the provider."
                : $"{project.Name} has no accounts. izzy auth add individual adds them.");
        var context = IdentityModel.ContextOf(auth.Program);
        var database = Database.Read(project, userSecrets, context);
        // Another context's database isn't the accounts' one.
        if (context is not null && database.Registration is null)
            throw new UsageException($"izzy can't find where {context} is registered (AddDbContext<{context}>), so it doesn't know which database holds the accounts. Change the account in the app, or register {context} with AddDbContext.");
        var model = IdentityModel.Read(project, auth.Program, context, database.Provider);
        if (model.TablesUnknown is { } unknown)
            throw new UsageException($"{unknown}, so izzy can't be sure which tables to use. Add a migration ({Database.Ef(project, "migrations add <Name>", context)}), or change the account in the app.");
        return (model, database, context);
    }

    // A database izzy opened and couldn't use: no Identity tables yet, or why.
    static UsageException AccountsFailed(ProjectInfo project, Database.State database, DbConnectionStringBuilder builder, string? context, Exception e, string what)
    {
        var (kind, _) = Database.ClassifyError(database, builder, e);
        return new UsageException(NoTable(e)
            ? $"The database has no Identity tables: {Database.Update(project, context)} makes them. ({e.Message.Trim()})"
            : $"izzy couldn't {what} ({kind}): {e.Message.Trim()}");
    }

    // The roles given, as the app spells them: Security/Roles.cs's (izzy add page users), else the ones its policies
    // ask for. With the Roles page (izzy add page roles), a role added there counts too: it must be in the database (added).
    List<string> GivenRoles(ProjectInfo project, Auth.State auth, IdentityModel model, string? context, List<string> roles, HashSet<string> added)
    {
        if (roles.Count == 0) return roles;
        // Without a role store, Identity puts no roles in a login: a role given would never count.
        if (model.Roles is null)
            throw new UsageException($"{context} is an IdentityUserContext, which keeps no roles, so izzy can't give one. Make it an IdentityDbContext with roles, or give access with claims.");
        if (!model.HasRoles)
            throw new UsageException($"{auth.ProgramCs}'s Identity has no .AddRoles<{model.RoleType}>(), so a role given here wouldn't reach anyone's login. izzy policy add <Name> --role {roles[0]} adds it, with a policy that asks for the role.");

        // A role as the app spells it: a login's role claim is the role's name, and RequireRole compares it by case.
        var policies = AppPolicies.Read(project);
        var rolesPath = AppUsers.RolesPath(policies.Path);
        var rolesFile = project.ReadFile(rolesPath);
        var known = rolesFile is not null ? AppUsers.RoleConstants(rolesFile).Values.ToList()
            : [.. policies.Policies.SelectMany(p => p.Roles).Distinct(StringComparer.Ordinal)];
        for (var i = 0; i < roles.Count; i++)
            roles[i] = known.FirstOrDefault(k => k.Equals(roles[i], StringComparison.OrdinalIgnoreCase))
                ?? (policies.Permissions && added.Add(roles[i]) ? roles[i] : null)
                ?? throw new UsageException(rolesFile is not null
                    ? $"{roles[i]} isn't one of the app's roles in {rolesPath}: {string.Join(", ", known)}. izzy policy add <Name> --role {roles[i]} adds one."
                    : known.Count == 0
                        ? $"No policy of {project.Name}'s asks for a role, so {roles[i]} would let no one in. izzy policy add <Name> --role {roles[i]} adds one."
                        : $"No policy of {project.Name}'s asks for the role {roles[i]}: {string.Join(", ", known)}. izzy policy add <Name> --role {roles[i]} adds one.");
        return [.. roles.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // izzy user set you@example.com --confirm-email --role Admin
    int SetUser(Args args)
    {
        const string usage = "izzy user set <email> [--confirm-email] [--role <Role> ...] [--remove-role <Role> ...] [--project <path>] [--dry-run] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var confirm = args.Switch("confirm-email");
        var roles = new List<string>();
        while (args.Take("role") is { } role) roles.AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var remove = new List<string>();
        while (args.Take("remove-role") is { } role) remove.AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        remove = [.. remove.Distinct(StringComparer.OrdinalIgnoreCase)];
        var json = args.Switch("json");
        var dryRun = args.Switch("dry-run");
        NoSettings(args);
        if (!confirm && roles.Count == 0 && remove.Count == 0)
            throw new UsageException($"Say what to change: --confirm-email, --role <Role>, --remove-role <Role>, or several. Usage: {usage}");
        if (roles.FirstOrDefault(r => remove.Contains(r, StringComparer.OrdinalIgnoreCase)) is { } both)
            throw new UsageException($"{both} is in both --role and --remove-role: say whether to give it or take it away.");
        var email = args.Words[2].Trim();
        var project = AppProject();
        var auth = Auth.Read(project, userSecrets);
        var (model, database, context) = AccountsModel(project, auth);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        roles = GivenRoles(project, auth, model, context, roles, added);
        // A role to take away needs only the role store; its name is the database's, whatever the app's roles are now.
        if (remove.Count > 0 && model.Roles is null)
            throw new UsageException($"{context} is an IdentityUserContext, which keeps no roles, so there's none to take away.");

        var (connection, builder, failed) = Database.Connect(database, 15);
        if (failed is not null)
            throw new UsageException($"izzy couldn't open the accounts' database: {(string?)failed["error"]?["message"]} izzy database check tests the connection.");
        using (connection!)
        {
            JsonObject result;
            try
            {
                connection!.Open();
                result = Accounts.Set(connection, model, database.Provider ?? "sqlite", email, confirm, roles, write: !dryRun, added, registers: auth.Registration, remove: remove);
            }
            catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or IOException)
            {
                throw AccountsFailed(project, database, builder!, context, e, "change the account");
            }
            if (json)
            {
                result["written"] = !dryRun;
                Print(result);
                return 0;
            }
            var verb = dryRun ? "Would " : "";
            if (confirm) output.WriteLine((bool)result["emailConfirmedBefore"]! ? $"{email}'s email is confirmed already." : $"{verb}{(dryRun ? "confirm" : "Confirmed")} {email}'s email.");
            foreach (var given in result["rolesGiven"]!.AsArray()) output.WriteLine($"{verb}{(dryRun ? "give" : "Gave")} {email} the {given} role.");
            foreach (var had in result["rolesHad"]!.AsArray()) output.WriteLine($"{email} has the {had} role already.");
            foreach (var taken in result["rolesRemoved"]!.AsArray()) output.WriteLine($"{(dryRun ? "Would take" : "Took")} the {taken} role from {email}.");
            foreach (var none in result["rolesNotHad"]!.AsArray()) output.WriteLine($"{email} doesn't have the {none} role.");
            // With add page users's check on every request, a change counts from the next page; otherwise from the next login.
            if (!dryRun && result["rolesGiven"]!.AsArray().Count + result["rolesRemoved"]!.AsArray().Count > 0)
                output.WriteLine(Regex.IsMatch(auth.Program, @"ValidationInterval\s*=\s*TimeSpan\.Zero") ? "It counts from their next page." : "It counts once the app next checks their login (every 30 minutes, unless the app sets another interval), or from their next login.");
            return 0;
        }
    }

    // izzy user add you@example.com --role Admin: an account made in the database, as an app without Register needs.
    // It has no password: in Development izzy prints the app's own link to set one, made as Forgot password makes it.
    int AddUser(Args args)
    {
        const string usage = "izzy user add <email> [--role <Role> ...] [--project <path>] [--dry-run] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var roles = new List<string>();
        while (args.Take("role") is { } role) roles.AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var json = args.Switch("json");
        var dryRun = args.Switch("dry-run");
        NoSettings(args);
        var email = args.Words[2].Trim();
        if (!Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            throw new UsageException($"\"{email}\" isn't an email address, such as you@example.com. The account's user name is its email.");
        var project = AppProject();
        var auth = Auth.Read(project, userSecrets);
        // Identity takes as user names only what its AllowedUserNameCharacters allows, by default letters a-z, digits
        // and -._@+: an account with another one can't log in or choose its password ("Username is invalid").
        var serverCode = string.Join("\n", Database.ServerSources(project).Select(s => s.Text));
        if (!Regex.IsMatch(email, @"^[a-zA-Z0-9\-._@+]+$") && !serverCode.Contains("AllowedUserNameCharacters", StringComparison.Ordinal))
            throw new UsageException($"izzy can't make an account for {email}: the app's user names take only letters a-z, digits and -._@+ (Identity's AllowedUserNameCharacters), so the account couldn't log in. To allow more, set options.User.AllowedUserNameCharacters in AddIdentityCore's options, then run izzy user add again.");
        var (model, database, context) = AccountsModel(project, auth);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        roles = GivenRoles(project, auth, model, context, roles, added);
        // The app's own columns, as its Register page fills them; refused here, so the dry run says so too.
        var filled = Accounts.Filled(model);

        var (connection, builder, failed) = Database.Connect(database, 15);
        if (failed is not null)
            throw new UsageException($"izzy couldn't open the accounts' database: {(string?)failed["error"]?["message"]} izzy database check tests the connection.");
        var stamp = Guid.NewGuid().ToString("N").ToUpperInvariant();
        JsonObject result;
        using (connection!)
        {
            try
            {
                connection!.Open();
                result = Accounts.Set(connection, model, database.Provider ?? "sqlite", email, false, roles, write: !dryRun, added, create: stamp, filled: filled);
            }
            catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or IOException)
            {
                throw AccountsFailed(project, database, builder!, context, e, "make the account");
            }
        }

        // How they get in: by email with no passwords; else a password, set at the app's reset link in Development.
        var at = auth.DevUrl ?? "https://localhost:<port>";
        var development = database.Environment.Equals("Development", StringComparison.OrdinalIgnoreCase);
        var noSender = Regex.IsMatch(auth.Program, @"\bIdentityNoOpEmailSender\b");
        var link = dryRun || auth.EmailLogin || !development ? null
            : PasswordLink.Make(serverCode, database.ContentRoot, (string)result["user"]!["id"]!, stamp, at);
        if (json)
        {
            result["written"] = !dryRun;
            result["logsInByEmail"] = auth.EmailLogin;
            result["passwordLink"] = link;
            Print(result);
            return 0;
        }
        output.WriteLine(dryRun ? $"Would make an account for {email}, its email confirmed." : $"Made an account for {email}, its email confirmed.");
        foreach (var given in result["rolesGiven"]!.AsArray()) output.WriteLine($"{(dryRun ? "Would give" : "Gave")} {email} the {given} role.");
        if (dryRun) return 0;
        var once = noSender ? " once the app sends email (izzy email add smtp)" : "";
        if (auth.EmailLogin)
            output.WriteLine(development
                ? $"It logs in by email at {at}/Account/Login{(noSender ? ": with no email sender, in Development the page shows the link and code" : "")}."
                : noSender
                    ? "It logs in by email at the app's /Account/Login, and the app can't send email: nobody can log in by email until it does. To send it: izzy email add smtp"
                    : "It logs in by email at the app's /Account/Login.");
        else if (link is not null)
        {
            output.WriteLine("Open this link to choose its password. It works once, for a day:");
            output.WriteLine($"  {link}");
            output.WriteLine($"If the page says the token is invalid, the app keeps its keys in a way izzy didn't see: Forgot password on the Login page emails a link{once}.");
        }
        else
            output.WriteLine(development
                ? $"izzy couldn't make a link to choose its password: the app keeps Data Protection's keys its own way. Forgot password on the Login page emails one{once}."
                : $"It has no password: Forgot password on the Login page emails a link to choose one{once}.");
        return 0;
    }

    // A table that isn't there: SQLite's "no such table", SQL Server's 208, PostgreSQL's 42P01.
    static bool NoTable(Exception e) => e switch
    {
        SqliteException q => q.SqliteErrorCode == 1 && q.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase),
        SqlException s => s.Number == 208,
        PostgresException p => p.SqlState == "42P01",
        _ => false,
    };
}

/// <summary>
/// ASP.NET Core Identity's tables, changed as UserManager and RoleManager would: an account found by its normalized
/// email, a role by its normalized name (made when the database hasn't it), each change with a new concurrency stamp.
/// The tables and columns are the model's (its migrations' names and schema); keys go back to the database as it gave
/// them, so string, Guid and int keys all work; a new role's key is a Guid, or the database's for a number.
/// </summary>
static class Accounts
{
    /// <summary>An account: its key as text, email, whether its email is confirmed, and its roles.</summary>
    public sealed record Account(string Id, string Email, bool Confirmed, List<string> Roles)
    {
        /// <summary>Its user name, which the preview orders accounts by (the email, as the starter makes them).</summary>
        public string UserName { get; init; } = "";
    }

    /// <summary>Every account, by email, with its roles; and every role the database has.</summary>
    public static (List<Account> Users, List<string> Roles) List(DbConnection connection, IdentityModel model, string provider)
    {
        string T(IdentityModel.Table t) => (t.Schema is { } schema && provider != "sqlite" ? Q(schema) + "." : "") + Q(t.Name);
        static string Q(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        string C(IdentityModel.Table t, string property) => Q(t.Column(property));
        static string Text(object? v) => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        var users = model.Users;
        var accounts = new List<Account>();
        var byId = new Dictionary<string, Account>(StringComparer.Ordinal);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"SELECT {C(users, "Id")}, {C(users, "Email")}, {C(users, "EmailConfirmed")}, {C(users, "UserName")} FROM {T(users)} ORDER BY {C(users, "NormalizedEmail")}";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var account = new Account(Text(reader.GetValue(0)), reader.IsDBNull(1) ? "" : reader.GetString(1),
                    !reader.IsDBNull(2) && Convert.ToBoolean(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture), [])
                { UserName = reader.IsDBNull(3) ? "" : reader.GetString(3) };
                accounts.Add(account);
                byId[account.Id] = account;
            }
        }
        var roles = new List<string>();
        if (model.Roles is { } r && model.UserRoles is { } ur && model.HasRoles)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"SELECT {C(r, "Name")} FROM {T(r)} ORDER BY {C(r, "Name")}";
                using var reader = command.ExecuteReader();
                while (reader.Read()) if (!reader.IsDBNull(0)) roles.Add(reader.GetString(0));
            }
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"SELECT a.{C(ur, "UserId")}, b.{C(r, "Name")} FROM {T(ur)} a JOIN {T(r)} b ON b.{C(r, "Id")} = a.{C(ur, "RoleId")} ORDER BY b.{C(r, "Name")}";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    if (byId.TryGetValue(Text(reader.GetValue(0)), out var account) && !reader.IsDBNull(1)) account.Roles.Add(reader.GetString(1));
            }
        }
        return (accounts, roles);
    }

    /// <summary>
    /// What a new account puts in the columns beyond Identity's, as the app's Register page would (new TUser(), then
    /// CreateAsync): each property's starting value, else its type's default. Refused, naming the column, where the
    /// column needs a value izzy can't tell.
    /// </summary>
    public static List<(string Property, object Value)> Filled(IdentityModel model)
    {
        var filled = new List<(string, object)>();
        foreach (var extra in model.UserExtras)
        {
            var type = extra.Type.TrimEnd('?');
            // EF's column for the type of a class in a hierarchy (TPH): the user class's name.
            var value = extra.Property == "Discriminator" && type == "string" ? model.UserType
                : extra.Initializer is { } start ? Start(start, type)
                : extra.Required && !extra.DatabaseDefault && !extra.Shadow ? Default(type) : null;
            if (value is not null)
            {
                filled.Add((extra.Property, value));
                continue;
            }
            if (!extra.Required || extra.DatabaseDefault) continue;
            var column = $"{model.Users.Name}.{model.Users.Column(extra.Property)}";
            if (extra.Shadow)
                throw new UsageException($"izzy can't make the account: {column} needs a value, and {model.UserType} has no {extra.Property} property to say which (EF Core keeps the column out of the class, as it does a foreign key). Make the account in the app.");
            throw new UsageException(extra.Initializer is { } unknown
                ? $"izzy can't make the account: {column} needs a value, and {model.UserType}.{extra.Property} starts as {unknown}, which izzy can't work out. Give the property a plain starting value (a literal, or DateTime.UtcNow), or make the account in the app."
                : $"izzy can't make the account: {column} needs a value, and {model.UserType}.{extra.Property} has none to start with. Give the property a starting value in {model.UserType}, such as = DateTime.UtcNow, or make the account in the app.");
        }
        return filled;
    }

    // A property's starting value as C# would make it, for the plain ones: a literal, now, a new Guid. Null otherwise.
    static object? Start(string code, string type)
    {
        code = code.TrimEnd('!').Trim();
        var number = System.Globalization.CultureInfo.InvariantCulture;
        switch (code)
        {
            case "DateTime.UtcNow": return DateTime.UtcNow;
            // Local times stored as UTC: PostgreSQL's timestamp with time zone takes only UTC, and the app's
            // Register page on another machine would give another zone anyway.
            case "DateTime.Now": return DateTime.UtcNow;
            case "DateTime.Today": return DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
            case "DateTime.UtcNow.Date": return DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
            case "DateTimeOffset.UtcNow": return DateTimeOffset.UtcNow;
            case "DateTimeOffset.Now": return DateTimeOffset.UtcNow;
            case "DateOnly.FromDateTime(DateTime.UtcNow)": return DateOnly.FromDateTime(DateTime.UtcNow);
            case "DateOnly.FromDateTime(DateTime.Now)" or "DateOnly.FromDateTime(DateTime.Today)": return DateOnly.FromDateTime(DateTime.Now);
            case "Guid.NewGuid()": return type == "string" ? Guid.NewGuid().ToString() : Guid.NewGuid();
            case "\"\"" or "string.Empty" or "String.Empty": return "";
            case "true": return true;
            case "false": return false;
            case "default": return Default(type);
            case "null": return null;
        }
        if (Regex.Match(code, @"^""(?<s>[^""\\]*)""$") is { Success: true } text) return text.Groups["s"].Value;
        if (Regex.Match(code, @"^(?<n>-?\d+(?:\.\d+)?)[mMdDfFlL]?$") is { Success: true } literal)
        {
            var n = literal.Groups["n"].Value;
            return type switch
            {
                "int" or "Int32" => int.TryParse(n, number, out var i) ? i : null,
                "long" or "Int64" => long.TryParse(n, number, out var l) ? l : null,
                "short" or "Int16" => short.TryParse(n, number, out var h) ? h : null,
                "byte" => byte.TryParse(n, number, out var b) ? b : null,
                "decimal" => decimal.Parse(n, number),
                "double" => double.Parse(n, number),
                "float" => float.Parse(n, number),
                _ => null,
            };
        }
        return null;
    }

    // The type's default, as a new object has it for a property with no starting value; null for a type izzy doesn't know.
    static object? Default(string type) => type switch
    {
        "bool" or "Boolean" => false,
        "int" or "Int32" => 0,
        "long" or "Int64" => 0L,
        "short" or "Int16" => (short)0,
        "byte" => (byte)0,
        "decimal" => 0m,
        "double" => 0d,
        "float" => 0f,
        "DateTime" => DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
        "DateTimeOffset" => DateTimeOffset.MinValue,
        "DateOnly" => DateOnly.MinValue,
        "TimeOnly" => TimeOnly.MinValue,
        "TimeSpan" => TimeSpan.Zero,
        "Guid" => Guid.Empty,
        _ => null,
    };

    /// <param name="existing">Roles given only when the database has them (ones added on the Roles page), never made.</param>
    /// <param name="registers">Whether people register in the app, for what to say when no account has the email.</param>
    /// <param name="create">
    /// The security stamp of an account to make (izzy user add), as UserManager.CreateAsync would: the email its user
    /// name, confirmed, no password. Refused when the email or user name has an account.
    /// </param>
    /// <param name="filled">A new account's other columns, by property (<see cref="Filled"/>).</param>
    /// <param name="remove">Roles taken away; one the account hasn't is noted (rolesNotHad), not refused.</param>
    public static JsonObject Set(DbConnection connection, IdentityModel model, string provider, string email, bool confirm, List<string> roles, bool write,
        IReadOnlySet<string>? existing = null, bool registers = true, string? create = null,
        IReadOnlyList<(string Property, object Value)>? filled = null, List<string>? remove = null)
    {
        filled ??= [];
        remove ??= [];
        DbTransaction? transaction = null;
        object? Scalar(string sql, params (string Name, object Value)[] values)
        {
            using var command = Command(connection, sql, values);
            return command.ExecuteScalar() is { } v and not DBNull ? v : null;
        }
        void Run(string sql, params (string Name, object Value)[] values)
        {
            using var command = Command(connection, sql, values);
            command.ExecuteNonQuery();
        }
        // Quoted names: SQLite has no schemas, so a schema the model names is left out there.
        string T(IdentityModel.Table t) => (t.Schema is { } schema && provider != "sqlite" ? Q(schema) + "." : "") + Q(t.Name);
        static string Q(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        string C(IdentityModel.Table t, string property) => Q(t.Column(property));

        var users = model.Users;
        var normalized = email.ToUpperInvariant();
        // UserManager.FindByEmailAsync refuses an email that several accounts have, and so does this.
        var count = Convert.ToInt32(Scalar($"SELECT COUNT(*) FROM {T(users)} WHERE {C(users, "NormalizedEmail")} = @email", ("email", normalized)), System.Globalization.CultureInfo.InvariantCulture);
        if (count > 1) throw new UsageException($"{count} accounts have the email {email}, so izzy can't tell which one to change. Change it in the app.");
        var userId = Scalar($"SELECT {C(users, "Id")} FROM {T(users)} WHERE {C(users, "NormalizedEmail")} = @email", ("email", normalized));
        if (create is not null)
        {
            if (userId is not null || Scalar($"SELECT {C(users, "Id")} FROM {T(users)} WHERE {C(users, "NormalizedUserName")} = @email", ("email", normalized)) is not null)
                throw new UsageException($"{email} has an account already. izzy user set {email} --role <Role> gives it a role.");
            if (model.Key is not ("string" or "Guid") && !model.KeyFromDatabase)
                throw new UsageException($"The app's keys are {model.Key}s, and izzy makes an account's key only for string, Guid and number keys. Make the account in the app.");
        }
        else if (userId is null)
            throw new UsageException(registers
                ? $"No account has the email {email}. Register it in the app first, then run this again."
                : $"No account has the email {email}, and the app has no Register page: izzy user add {email} makes it, and takes --role too.");
        var confirmed = userId is not null && Scalar($"SELECT {C(users, "EmailConfirmed")} FROM {T(users)} WHERE {C(users, "Id")} = @id", ("id", userId)) is { } flag
            && Convert.ToBoolean(flag, System.Globalization.CultureInfo.InvariantCulture);
        // Serializable when a role is taken away: the last-Admin check and the delete see one state, so two
        // removals at once (izzy and the app's Users page) can't both pass.
        transaction = write ? remove.Count > 0 ? connection.BeginTransaction(System.Data.IsolationLevel.Serializable) : connection.BeginTransaction() : null;
        using var _ = transaction;
        if (create is not null && write)
        {
            // As UserManager.CreateAsync makes it: the email its user name, the lockout on, no password; confirmed,
            // since the developer made it.
            // The app's own columns (the user class's Created…) as its Register page fills them.
            var columns = string.Join(", ", new[] { "UserName", "NormalizedUserName", "Email", "NormalizedEmail", "EmailConfirmed", "SecurityStamp", "ConcurrencyStamp",
                "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount" }.Concat(filled.Select(f => f.Property)).Select(p => C(users, p)));
            var parameters = "@email, @normalized, @email, @normalized, @yes, @security, @stamp, @no, @no, @yes, @zero"
                + string.Concat(filled.Select((_, i) => $", @extra{i}"));
            (string, object)[] values = [("email", email), ("normalized", normalized), ("yes", true), ("no", false), ("security", create), ("stamp", Guid.NewGuid().ToString()), ("zero", 0),
                .. filled.Select((f, i) => ($"extra{i}", f.Value))];
            if (model.KeyFromDatabase)
                userId = Scalar(provider == "sqlserver"
                    ? $"INSERT INTO {T(users)} ({columns}) OUTPUT INSERTED.{C(users, "Id")} VALUES ({parameters})"
                    : $"INSERT INTO {T(users)} ({columns}) VALUES ({parameters}) RETURNING {C(users, "Id")}", values);
            else
            {
                userId = model.Key == "Guid" ? Guid.NewGuid() : Guid.NewGuid().ToString();
                Run($"INSERT INTO {T(users)} ({C(users, "Id")}, {columns}) VALUES (@id, {parameters})", [("id", userId), .. values]);
            }
            confirmed = true;
        }
        if (confirm && !confirmed && write)
            Run($"UPDATE {T(users)} SET {C(users, "EmailConfirmed")} = @yes, {C(users, "ConcurrencyStamp")} = @stamp WHERE {C(users, "Id")} = @id", ("yes", true), ("stamp", Guid.NewGuid().ToString()), ("id", userId!));
        var given = new JsonArray();
        var had = new JsonArray();
        if (roles.Count > 0)
        {
            var (r, ur) = (model.Roles!, model.UserRoles!);
            foreach (var asked in roles)
            {
                var roleId = Scalar($"SELECT {C(r, "Id")} FROM {T(r)} WHERE {C(r, "NormalizedName")} = @name", ("name", asked.ToUpperInvariant()));
                // As the database spells it, when it has it.
                var role = roleId is null ? asked : Scalar($"SELECT {C(r, "Name")} FROM {T(r)} WHERE {C(r, "Id")} = @id", ("id", roleId)) as string ?? asked;
                if (roleId is null && existing?.Contains(role) == true)
                    throw new UsageException($"{role} isn't one of the app's roles: add it on the Roles page (/{AppRoles.Route}) first.");
                if (roleId is not null && userId is not null && Scalar($"SELECT {C(ur, "RoleId")} FROM {T(ur)} WHERE {C(ur, "UserId")} = @user AND {C(ur, "RoleId")} = @role", ("user", userId), ("role", roleId)) is not null)
                {
                    had.Add(role);
                    continue;
                }
                given.Add(role);
                if (roleId is null && model.Key is not ("string" or "Guid") && !model.KeyFromDatabase)
                    throw new UsageException($"The app's keys are {model.Key}s, and izzy makes a role's key only for string, Guid and number keys. Make the {role} role in the app first (RoleManager.CreateAsync), then run this again.");
                if (!write) continue;
                if (roleId is null)
                {
                    var columns = $"{C(r, "Name")}, {C(r, "NormalizedName")}, {C(r, "ConcurrencyStamp")}";
                    (string, object)[] values = [("name", role), ("normalized", role.ToUpperInvariant()), ("stamp", Guid.NewGuid().ToString())];
                    if (model.KeyFromDatabase)
                        // An identity column: the database makes the key, and says which.
                        roleId = Scalar(provider == "sqlserver"
                            ? $"INSERT INTO {T(r)} ({columns}) OUTPUT INSERTED.{C(r, "Id")} VALUES (@name, @normalized, @stamp)"
                            : $"INSERT INTO {T(r)} ({columns}) VALUES (@name, @normalized, @stamp) RETURNING {C(r, "Id")}", values);
                    else
                    {
                        // As Identity makes them: a Guid, as text for string keys.
                        roleId = model.Key == "Guid" ? Guid.NewGuid() : Guid.NewGuid().ToString();
                        Run($"INSERT INTO {T(r)} ({C(r, "Id")}, {columns}) VALUES (@id, @name, @normalized, @stamp)", [("id", roleId), .. values]);
                    }
                }
                Run($"INSERT INTO {T(ur)} ({C(ur, "UserId")}, {C(ur, "RoleId")}) VALUES (@user, @role)", ("user", userId!), ("role", roleId!));
            }
        }
        // As UserManager.RemoveFromRoleAsync: the account's row in the user-roles table goes; the role stays.
        var removed = new JsonArray();
        var notHad = new JsonArray();
        if (remove.Count > 0 && userId is not null)
        {
            var (r, ur) = (model.Roles!, model.UserRoles!);
            foreach (var asked in remove)
            {
                var roleId = Scalar($"SELECT {C(r, "Id")} FROM {T(r)} WHERE {C(r, "NormalizedName")} = @name", ("name", asked.ToUpperInvariant()));
                var role = roleId is null ? asked : Scalar($"SELECT {C(r, "Name")} FROM {T(r)} WHERE {C(r, "Id")} = @id", ("id", roleId)) as string ?? asked;
                if (roleId is null || Scalar($"SELECT {C(ur, "RoleId")} FROM {T(ur)} WHERE {C(ur, "UserId")} = @user AND {C(ur, "RoleId")} = @role", ("user", userId), ("role", roleId)) is null)
                {
                    notHad.Add(role);
                    continue;
                }
                // The Admin role (izzy's Users and Roles pages, the CRM kit) manages everyone else's: someone must keep it.
                // Only accounts that can log in count: one locked out (the CRM kit's Deactivate, LockoutEnd far ahead) can't manage anyone.
                if (role.Equals("Admin", StringComparison.OrdinalIgnoreCase) && !OtherActive(roleId, userId))
                    throw new UsageException($"{email} is the only account with the {role} role that can log in, so taking it away would leave nobody who can manage the app's people and roles. Give another account the role first (izzy user set <email> --role {role}), then take it from {email}.");
                removed.Add(role);
                if (write)
                    Run($"DELETE FROM {T(ur)} WHERE {C(ur, "UserId")} = @user AND {C(ur, "RoleId")} = @role", ("user", userId), ("role", roleId));
            }
        }
        // As UserManager.AddToRoleAsync and RemoveFromRoleAsync: a new security stamp, so the app's stamp check
        // (SecurityStampValidator) logs the person in again with the roles they have now.
        if (write && create is null && userId is not null && given.Count + removed.Count > 0)
            Run($"UPDATE {T(users)} SET {C(users, "SecurityStamp")} = @security, {C(users, "ConcurrencyStamp")} = @stamp WHERE {C(users, "Id")} = @id",
                ("security", Guid.NewGuid().ToString("N").ToUpperInvariant()), ("stamp", Guid.NewGuid().ToString()), ("id", userId));
        transaction?.Commit();
        var result = new JsonObject
        {
            ["user"] = new JsonObject { ["id"] = Convert.ToString(userId, System.Globalization.CultureInfo.InvariantCulture), ["email"] = email },
            ["emailConfirmedBefore"] = confirmed && create is null,
            ["emailConfirmed"] = confirmed || confirm || create is not null,
            ["rolesGiven"] = given,
            ["rolesHad"] = had,
            ["rolesRemoved"] = removed,
            ["rolesNotHad"] = notHad,
        };
        if (create is not null)
        {
            result["created"] = true;
            var columns = new JsonObject();
            foreach (var (property, value) in filled)
                columns[property] = value switch
                {
                    DateTime d => d.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                    DateTimeOffset o => o.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                    DateOnly d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    bool b => b,
                    string s => s,
                    int or long or short or byte or decimal or double or float => JsonValue.Create(Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture)),
                    _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
                };
            result["filled"] = columns;
        }
        return result;

        // Whether an account other than this one has the role and can log in: not locked out (LockoutEnd past or none).
        bool OtherActive(object roleId, object user)
        {
            using var command = Command(connection, $"SELECT u.{C(users, "LockoutEnd")} FROM {T(model.UserRoles!)} a JOIN {T(users)} u ON u.{C(users, "Id")} = a.{C(model.UserRoles!, "UserId")} WHERE a.{C(model.UserRoles!, "RoleId")} = @role AND a.{C(model.UserRoles!, "UserId")} <> @user",
                [("role", roleId), ("user", user)]);
            command.Transaction = transaction;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0)) return true;
                DateTimeOffset? end = reader.GetValue(0) switch
                {
                    DateTimeOffset o => o,
                    DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, d.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : d.Kind)),
                    string text when DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
                    _ => null,
                };
                if (end is null || end <= DateTimeOffset.UtcNow) return true;
            }
            return false;
        }

        DbCommand Command(DbConnection c, string sql, (string Name, object Value)[] values)
        {
            var command = c.CreateCommand();
            command.CommandText = sql;
            command.Transaction = transaction;
            foreach (var (name, value) in values)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@" + name;
                parameter.Value = value;
                command.Parameters.Add(parameter);
            }
            return command;
        }
    }
}

/// <summary>
/// The app's own link to choose a password (Components/Account/Pages/ResetPassword.razor), as Forgot password makes
/// it: a reset token from Identity's default token provider (DataProtectorTokenProvider: the time, the account's id,
/// the purpose and its security stamp, protected), with the Data Protection keys the app uses in Development on this
/// machine (the user's key folder, the app's content root as its name).
/// </summary>
static class PasswordLink
{
    /// <summary>The link, or null when the app keeps the keys its own way (PersistKeysTo…, ProtectKeysWith…).</summary>
    /// <param name="serverCode">The server project's C# code, every file of it: keys may be set up in an extension method.</param>
    public static string? Make(string serverCode, string contentRoot, string userId, string securityStamp, string at)
    {
        if (Regex.IsMatch(serverCode, @"\.(PersistKeysTo\w+|ProtectKeysWith\w+|DisableAutomaticKeyGeneration|UseEphemeralDataProtectionProvider)\s*\(")) return null;
        // The app's name for its keys: SetApplicationName's, else its content root ending in a separator, as ASP.NET
        // Core's HostingApplicationDiscriminator gives it.
        var name = Regex.Match(serverCode, @"\.SetApplicationName\(\s*""(?<n>[^""]+)""\s*\)") is { Success: true } m ? m.Groups["n"].Value
            : Regex.IsMatch(serverCode, @"\.SetApplicationName\(") ? null
            : contentRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (name is null) return null;
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName(name);
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetDataProtector("DataProtectorTokenProvider");

        // As DataProtectorTokenProvider.GenerateAsync writes it, for UserManager's ResetPassword purpose.
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, new System.Text.UTF8Encoding(false, true), leaveOpen: true))
        {
            writer.Write(DateTimeOffset.UtcNow.UtcTicks);
            writer.Write(userId);
            writer.Write("ResetPassword");
            writer.Write(securityStamp);
        }
        var token = Convert.ToBase64String(protector.Protect(stream.ToArray()));
        var code = WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(token));
        return $"{at}/Account/ResetPassword?userId={Uri.EscapeDataString(userId)}&code={code}";
    }
}
