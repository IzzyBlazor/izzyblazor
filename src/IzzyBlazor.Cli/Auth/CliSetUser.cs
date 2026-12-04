using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace IzzyBlazor.Cli;

// izzy user set: an account's confirmed email and roles, in the app's database.
sealed partial class Cli
{
    // izzy user set you@example.com --confirm-email --role Admin
    int SetUser(Args args)
    {
        const string usage = "izzy user set <email> [--confirm-email] [--role <Role> ...] [--project <path>] [--dry-run] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var confirm = args.Switch("confirm-email");
        var roles = new List<string>();
        while (args.Take("role") is { } role) roles.AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var json = args.Switch("json");
        var dryRun = args.Switch("dry-run");
        NoSettings(args);
        if (!confirm && roles.Count == 0) throw new UsageException($"Say what to change: --confirm-email, --role <Role> or both. Usage: {usage}");
        var email = args.Words[2].Trim();
        var project = AppProject();
        var auth = Auth.Read(project, userSecrets);
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} logs people in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, which keeps people's accounts and roles: change them at the provider."
                : $"{project.Name} has no accounts. izzy auth add individual adds them.");

        // The accounts' database: the context Identity's stores use, and its tables as its migrations made them.
        var context = IdentityModel.ContextOf(auth.Program);
        var database = Database.Read(project, userSecrets, context);
        // Another context's database isn't the accounts' one.
        if (context is not null && database.Registration is null)
            throw new UsageException($"izzy can't find where {context} is registered (AddDbContext<{context}>), so it doesn't know which database holds the accounts. Change the account in the app, or register {context} with AddDbContext.");
        var model = IdentityModel.Read(project, auth.Program, context, database.Provider);
        if (model.TablesUnknown is { } unknown)
            throw new UsageException($"{unknown}, so izzy can't be sure which tables to change. Add a migration (dotnet ef migrations add <Name>{(context is null ? "" : $" --context {context}")}), or change the account in the app.");

        // Without a role store, Identity puts no roles in a login: a role given would never count.
        if (roles.Count > 0 && model.Roles is null)
            throw new UsageException($"{context} is an IdentityUserContext, which keeps no roles, so izzy can't give one. Make it an IdentityDbContext with roles, or give access with claims.");
        if (roles.Count > 0 && !model.HasRoles)
            throw new UsageException($"{auth.ProgramCs}'s Identity has no .AddRoles<{model.RoleType}>(), so a role given here wouldn't reach anyone's login. izzy add page users (or izzy policy add --role) adds it.");

        // A role as the app spells it: a login's role claim is the role's name, and RequireRole compares it by case.
        // The app's roles are Security/Roles.cs's (izzy add page users), else the roles its policies ask for.
        var policies = AppPolicies.Read(project);
        var rolesPath = AppUsers.RolesPath(policies.Path);
        var rolesFile = project.ReadFile(rolesPath);
        var known = rolesFile is not null ? AppUsers.RoleConstants(rolesFile).Values.ToList()
            : [.. policies.Policies.SelectMany(p => p.Roles).Distinct(StringComparer.Ordinal)];
        // With the Roles page (izzy add page roles), a role added there is the app's too: it must be in the database.
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < roles.Count; i++)
            roles[i] = known.FirstOrDefault(k => k.Equals(roles[i], StringComparison.OrdinalIgnoreCase))
                ?? (policies.Permissions && added.Add(roles[i]) ? roles[i] : null)
                ?? throw new UsageException(rolesFile is not null
                    ? $"{roles[i]} isn't one of the app's roles in {rolesPath}: {string.Join(", ", known)}. izzy policy add --role adds one."
                    : known.Count == 0
                        ? $"No policy of {project.Name}'s asks for a role, so {roles[i]} would let no one in. izzy policy add <Name> --role {roles[i]} adds one."
                        : $"No policy of {project.Name}'s asks for the role {roles[i]}: {string.Join(", ", known)}. izzy policy add <Name> --role {roles[i]} adds one.");
        roles = [.. roles.Distinct(StringComparer.OrdinalIgnoreCase)];

        var (connection, builder, failed) = Database.Connect(database, 15, readOnly: dryRun);
        if (failed is not null)
            throw new UsageException($"izzy couldn't open the accounts' database: {(string?)failed["error"]?["message"]} izzy database check tests the connection.");
        using (connection!)
        {
            JsonObject result;
            try
            {
                connection!.Open();
                result = Accounts.Set(connection, model, database.Provider ?? "sqlite", email, confirm, roles, write: !dryRun, added);
            }
            catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or IOException)
            {
                var (kind, _) = Database.ClassifyError(database, builder!, e);
                throw new UsageException(NoTable(e)
                    ? $"The database has no Identity tables: dotnet ef database update{(context is null ? "" : $" --context {context}")} makes them. ({e.Message.Trim()})"
                    : $"izzy couldn't change the account ({kind}): {e.Message.Trim()}");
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
            // With add page users's check on every request, a role counts from the next page; otherwise from the next login.
            if (!dryRun && result["rolesGiven"]!.AsArray().Count > 0)
                output.WriteLine(Regex.IsMatch(auth.Program, @"ValidationInterval\s*=\s*TimeSpan\.Zero") ? "It counts from their next page." : "It counts from their next login.");
            return 0;
        }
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
    /// <param name="existing">Roles given only when the database has them (ones added on the Roles page), never made.</param>
    public static JsonObject Set(DbConnection connection, IdentityModel model, string provider, string email, bool confirm, List<string> roles, bool write, IReadOnlySet<string>? existing = null)
    {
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
        var userId = Scalar($"SELECT {C(users, "Id")} FROM {T(users)} WHERE {C(users, "NormalizedEmail")} = @email", ("email", normalized))
            ?? throw new UsageException($"No account has the email {email}. Register it in the app first, then run this again.");
        var confirmed = Scalar($"SELECT {C(users, "EmailConfirmed")} FROM {T(users)} WHERE {C(users, "Id")} = @id", ("id", userId)) is { } flag
            && Convert.ToBoolean(flag, System.Globalization.CultureInfo.InvariantCulture);
        transaction = write ? connection.BeginTransaction() : null;
        using var _ = transaction;
        if (confirm && !confirmed && write)
            Run($"UPDATE {T(users)} SET {C(users, "EmailConfirmed")} = @yes, {C(users, "ConcurrencyStamp")} = @stamp WHERE {C(users, "Id")} = @id", ("yes", true), ("stamp", Guid.NewGuid().ToString()), ("id", userId));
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
                if (roleId is not null && Scalar($"SELECT {C(ur, "RoleId")} FROM {T(ur)} WHERE {C(ur, "UserId")} = @user AND {C(ur, "RoleId")} = @role", ("user", userId), ("role", roleId)) is not null)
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
                Run($"INSERT INTO {T(ur)} ({C(ur, "UserId")}, {C(ur, "RoleId")}) VALUES (@user, @role)", ("user", userId), ("role", roleId!));
            }
        }
        transaction?.Commit();
        return new JsonObject
        {
            ["user"] = new JsonObject { ["id"] = Convert.ToString(userId, System.Globalization.CultureInfo.InvariantCulture), ["email"] = email },
            ["emailConfirmedBefore"] = confirmed,
            ["emailConfirmed"] = confirmed || confirm,
            ["rolesGiven"] = given,
            ["rolesHad"] = had,
        };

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
