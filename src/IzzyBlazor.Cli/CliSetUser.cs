using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy set user: an account's confirmed email and roles, in the app's database.
sealed partial class Cli
{
    // izzy set user you@example.com --confirm-email --role Admin
    int SetUser(Args args)
    {
        const string usage = "izzy set user <email> [--confirm-email] [--role <Role> ...] [--project <path>] [--dry-run] [--json]";
        Words(args, 3, $"Usage: {usage}");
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
                ? $"{project.Name} signs in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, which keeps people's accounts and roles: change them at the provider."
                : $"{project.Name} has no accounts. izzy add auth individual adds them.");

        // The app's roles, when it keeps them in Security/Roles.cs (izzy add users): a role is one of them.
        var policies = AppPolicies.Read(project);
        var rolesPath = AppUsers.RolesPath(policies.Path);
        if (project.ReadFile(rolesPath) is { } rolesFile)
        {
            var known = AppUsers.RoleConstants(rolesFile).Values.ToList();
            for (var i = 0; i < roles.Count; i++)
                roles[i] = known.FirstOrDefault(k => k.Equals(roles[i], StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException($"{roles[i]} isn't one of the app's roles in {rolesPath}: {string.Join(", ", known)}. izzy add policy --role adds one.");
        }
        roles = [.. roles.Distinct(StringComparer.OrdinalIgnoreCase)];

        // The accounts' database: the context Identity's stores use.
        var context = Regex.Match(auth.Program, @"AddEntityFrameworkStores<\s*(?:[\w.]+\.)?(?<c>\w+)\s*>") is { Success: true } stores ? stores.Groups["c"].Value : null;
        var database = Database.Read(project, userSecrets, context);
        var (connection, builder, failed) = Database.Connect(database, 15, readOnly: dryRun);
        if (failed is not null)
            throw new UsageException($"izzy couldn't open the accounts' database: {(string?)failed["error"]?["message"]}");
        using (connection!)
        {
            JsonObject result;
            try
            {
                connection!.Open();
                result = Accounts.Set(connection, email, confirm, roles, write: !dryRun);
            }
            catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or IOException)
            {
                var (kind, _) = Database.ClassifyError(database, builder!, e);
                throw new UsageException(kind == "other" && e is DbException && Regex.IsMatch(e.Message, "AspNetUsers|AspNetRoles|AspNetUserRoles", RegexOptions.IgnoreCase)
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
            // With add users' check on every request, a role counts from the next page; otherwise from the next sign-in.
            if (!dryRun && result["rolesGiven"]!.AsArray().Count > 0)
                output.WriteLine(Regex.IsMatch(auth.Program, @"ValidationInterval\s*=\s*TimeSpan\.Zero") ? "It counts from their next page." : "It counts from their next sign-in.");
            return 0;
        }
    }
}

/// <summary>
/// ASP.NET Core Identity's tables, changed as UserManager and RoleManager would: an account found by its normalized
/// email, a role by its normalized name (made when the database hasn't it), each change with a new concurrency stamp.
/// The SQL is the same for SQLite, SQL Server and PostgreSQL: quoted names, parameters.
/// </summary>
static class Accounts
{
    public static JsonObject Set(DbConnection connection, string email, bool confirm, List<string> roles, bool write)
    {
        DbTransaction? transaction = null;
        string? Scalar(string sql, params (string Name, object Value)[] values)
        {
            using var command = Command(connection, sql, values);
            return command.ExecuteScalar() is { } v and not DBNull ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        void Run(string sql, params (string Name, object Value)[] values)
        {
            using var command = Command(connection, sql, values);
            command.ExecuteNonQuery();
        }

        var normalized = email.ToUpperInvariant();
        var userId = Scalar("""SELECT "Id" FROM "AspNetUsers" WHERE "NormalizedEmail" = @email""", ("email", normalized))
            ?? throw new UsageException($"No account has the email {email}. Register it in the app first, then run this again.");
        var confirmed = Scalar("""SELECT "EmailConfirmed" FROM "AspNetUsers" WHERE "Id" = @id""", ("id", userId)) is "1" or "True" or "true";
        transaction = write ? connection.BeginTransaction() : null;
        using var _ = transaction;
        if (confirm && !confirmed && write)
            Run("""UPDATE "AspNetUsers" SET "EmailConfirmed" = @yes, "ConcurrencyStamp" = @stamp WHERE "Id" = @id""", ("yes", true), ("stamp", Guid.NewGuid().ToString()), ("id", userId));
        var given = new JsonArray();
        var had = new JsonArray();
        foreach (var role in roles)
        {
            var roleId = Scalar("""SELECT "Id" FROM "AspNetRoles" WHERE "NormalizedName" = @name""", ("name", role.ToUpperInvariant()));
            if (roleId is not null && Scalar("""SELECT "RoleId" FROM "AspNetUserRoles" WHERE "UserId" = @user AND "RoleId" = @role""", ("user", userId), ("role", roleId)) is not null)
            {
                had.Add(role);
                continue;
            }
            given.Add(role);
            if (!write) continue;
            if (roleId is null)
            {
                roleId = Guid.NewGuid().ToString();
                Run("""INSERT INTO "AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyStamp") VALUES (@id, @name, @normalized, @stamp)""",
                    ("id", roleId), ("name", role), ("normalized", role.ToUpperInvariant()), ("stamp", Guid.NewGuid().ToString()));
            }
            Run("""INSERT INTO "AspNetUserRoles" ("UserId", "RoleId") VALUES (@user, @role)""", ("user", userId), ("role", roleId));
        }
        transaction?.Commit();
        return new JsonObject
        {
            ["user"] = new JsonObject { ["id"] = userId, ["email"] = email },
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
