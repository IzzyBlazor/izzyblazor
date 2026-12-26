using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add page <template> --help --json in an app: whether the template fits it, what it still needs, and whether
// the app has it, so a front end shows the gates before the click rather than after a failed preview.
sealed partial class Cli
{
    /// <summary>
    /// The page templates' admin policy, as data: the policy each asks for and the roles that have it (in the app when
    /// it has the policy, else the role izzy gives it).
    /// </summary>
    static readonly Dictionary<string, string> AdminPolicies = new()
    {
        ["users"] = AppUsers.Policy, ["roles"] = AppRoles.Policy, ["audit-log"] = AppAuditLog.Policy, ["help-center"] = AppHelpCenter.Policy,
    };

    /// <summary>The name izzy suggests for the migration that makes a page template's tables, by template; the others have none.</summary>
    static readonly Dictionary<string, string> TemplateMigrations = new()
    {
        ["notifications"] = "Notifications", ["notes"] = "Notes", ["contact-form"] = "ContactForm", ["help-center"] = "HelpCenter", ["audit-log"] = "AuditLog", ["users"] = "Users",
    };

    /// <summary>
    /// Where a page template goes with its default settings, or null for one with no address of its own: notes is a
    /// section of other pages, and a reports page's address and a blank page's come from the name they're given.
    /// </summary>
    static string? TemplateRoute(ItemManifest m) => m.Id switch
    {
        "users" => "/" + AppUsers.Route,
        "roles" => "/" + AppRoles.Route,
        "audit-log" => "/" + AppAuditLog.Route,
        "notifications" => "/" + AppNotifications.Route,
        "access-denied" => "/Account/AccessDenied",
        _ => m.Parameters.FirstOrDefault(p => p.Name == "Route")?.Default is { Length: > 0 } route ? "/" + route : null,
    };

    /// <summary>
    /// fits (true, or false with reason: the sentence the add prints), missing (what the template needs that the app
    /// hasn't, by id: individual-accounts, sign-in, ef-database, email) and has (null, or each copy the app has:
    /// { files, route, mode? }, or { starter: true, files, route } for the starter's own Access denied page).
    /// </summary>
    JsonObject TemplateInApp(ItemDefinition item, ProjectInfo project)
    {
        var m = item.Manifest;
        Auth.State? auth = null;
        try { auth = Auth.Read(project, userSecrets); }
        catch (UsageException) { }
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        var individual = auth?.Individual == true;
        var signsIn = individual || auth?.Entra == true || auth?.Oidc == true;
        var missing = new List<string>();
        switch (m.Id)
        {
            case "users":
                if (!individual) missing.Add("individual-accounts");
                if (!Regex.IsMatch(program, @"\bAddEntityFrameworkStores\b")) missing.Add("ef-database");
                break;
            case "roles":
            case "access-denied":
                if (!individual) missing.Add("individual-accounts");
                break;
            case "notifications":
                if (!individual) missing.Add("individual-accounts");
                if (!Regex.IsMatch(program, @"\bAddEntityFrameworkStores\b")) missing.Add("ef-database");
                if (project.ReadFile(project.Host + "Email/EmailSender.cs") is null) missing.Add("email");
                break;
            case "contact-form":
                if (!Regex.IsMatch(program, @"\bAddDbContext(Factory|Pool|PooledFactory)?<")) missing.Add("ef-database");
                if (project.ReadFile(project.Host + "Email/EmailSender.cs") is null) missing.Add("email");
                break;
            case "reports":
                if (!Regex.IsMatch(program, @"\bAddDbContext(Factory|Pool|PooledFactory)?<")) missing.Add("ef-database");
                break;
            case "help-center":
            case "audit-log":
                if (!signsIn) missing.Add("sign-in");
                if (!Regex.IsMatch(program, @"\bAddDbContext(Factory|Pool|PooledFactory)?<")) missing.Add("ef-database");
                break;
        }

        // The admin pages: what their own add says. The rest: what they need, in the words of the add's check.
        string? reason = null;
        var migration = TemplateMigrations.GetValueOrDefault(m.Id);
        if (m.Id is "users" or "roles" or "audit-log" or "notifications" or "help-center" or "contact-form" or "notes")
        {
            try
            {
                var state = auth ?? Auth.Read(project, userSecrets);
                var notes = m.Id switch
                {
                    "users" => AppUsers.Add(project, state, item, []).Notes,
                    "roles" => AppRoles.Add(project, state, item).Notes,
                    "notifications" => AppNotifications.Add(project, state, item).Notes,
                    "notes" => AppNotes.Add(project, state, item).Notes,
                    "help-center" => AppHelpCenter.Add(project, state, item, new Dictionary<string, string>()).Notes,
                    // The starter's own Contact page has the default address: that asks for a --route, and doesn't stop the form from fitting.
                    "contact-form" => AppContactForm.Add(project, state, item, !AppContactForm.In(project) && Pages.RouteOf(project, "contact") is not null
                        ? new Dictionary<string, string> { ["Route"] = "contact-us" } : []).Notes,
                    _ => AppAuditLog.Add(project, state, item).Notes,
                };
                // What this app needs, as the add says it: none when the tables or columns are there already.
                migration = notes.Select(n => Regex.Match(n, @"\bmigrations add (?<name>\w+)")).FirstOrDefault(n => n.Success)?.Groups["name"].Value;
            }
            catch (Exception e) when (e is UsageException or GenerationException)
            {
                reason = e.Message;
            }
        }
        else if (m.Id == "reports" && missing.Count > 0)
            reason = $"The reports page reads a model's records from a database, and {project.Name} has none. izzy database add adds one; --sample makes the page with its own orders.";
        else if (missing.Count > 0)
        {
            reason = m.Checks.FirstOrDefault(c => c.If is null && c.File == "Program.cs" && Regex.IsMatch(program, c.Pattern))?.Message
                ?? $"{m.Name} needs {string.Join(" and ", missing)}, which {project.Name} hasn't.";
        }

        var result = new JsonObject
        {
            ["fits"] = reason is null,
            ["reason"] = reason,
            ["missing"] = new JsonArray([.. missing.Select(x => (JsonNode)x)]),
            ["has"] = Has(m, project),
            ["migration"] = migration,
        };
        if (m.Id == "reports") result["models"] = Crud.ReportModels(project);
        return result;
    }

    // Each copy of the template the app has: its .izzy/items.json entries (Legal can be added more than once), else the
    // admin pages' own files, else the starter's Access denied page.
    static JsonArray? Has(ItemManifest m, ProjectInfo project)
    {
        var copies = new JsonArray();
        JsonArray items;
        try { items = JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] as JsonArray ?? []; }
        catch (JsonException) { items = []; }
        // The admin pages' address is known; another template's is its first page's @page.
        string? RouteIn(IEnumerable<string> files) => m.Id switch { "users" => "/" + AppUsers.Route, "roles" => "/" + AppRoles.Route, "audit-log" => "/" + AppAuditLog.Route, "notifications" => "/" + AppNotifications.Route, _ => null }
            ?? files.Where(f => f.EndsWith(".razor", StringComparison.Ordinal))
            .Select(f => project.ReadFile(f) is { } text ? Regex.Match(text, @"^\s*@page\s+""(?<r>[^""]*)""", RegexOptions.Multiline) : Match.Empty)
            .FirstOrDefault(x => x.Success)?.Groups["r"].Value;
        foreach (var entry in items.OfType<JsonObject>().Where(i => (string?)i["id"] == m.Id))
        {
            var files = (entry["files"] as JsonArray ?? []).Select(f => (string?)f).OfType<string>().Where(f => project.ReadFile(f) is not null).ToList();
            if (files.Count == 0) continue;
            var copy = new JsonObject { ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)]), ["route"] = RouteIn(files) };
            if (m.Id == "users") copy["mode"] = AppUsers.ModeOf(project);
            copies.Add(copy);
        }
        if (copies.Count == 0)
        {
            // Made before items.json recorded files (or by a kit): the page itself.
            var page = m.Id switch
            {
                "users" => AppUsers.PageOf(project),
                "roles" => project.ReadFile(project.Host + AppRoles.Page) is not null ? project.Host + AppRoles.Page : null,
                "audit-log" => AppAuditLog.In(project) && project.ReadFile(project.Host + AppAuditLog.Page) is not null ? project.Host + AppAuditLog.Page : null,
                "help-center" => AppHelpCenter.In(project) ? project.Host + AppHelpCenter.Page : null,
                "contact-form" => AppContactForm.In(project) ? project.Host + AppContactForm.Page : null,
                "notifications" => AppNotifications.In(project) && project.ReadFile(project.Host + AppNotifications.Page) is not null ? project.Host + AppNotifications.Page : null,
                _ => null,
            };
            if (page is not null)
            {
                var copy = new JsonObject { ["files"] = new JsonArray(page), ["route"] = RouteIn([page]) };
                if (m.Id == "users") copy["mode"] = AppUsers.ModeOf(project);
                copies.Add(copy);
            }
            // The login starter's own Access denied page, which the template replaces (--overwrite).
            else if (m.Id == "access-denied" && m.Writes.Count > 0 && project.Host + m.Writes[0] is var starter && project.ReadFile(starter) is not null)
                copies.Add(new JsonObject { ["starter"] = true, ["files"] = new JsonArray(starter), ["route"] = RouteIn([starter]) });
        }
        return copies.Count == 0 ? null : copies;
    }

    // The policy an admin page asks for, and the roles that have it: the app's when it has the policy, else Admin.
    static JsonObject? AdminAccess(string id, ProjectInfo? project)
    {
        if (!AdminPolicies.TryGetValue(id, out var policy)) return null;
        var roles = project is not null && AppPolicies.Read(project).Find(policy) is { Roles.Count: > 0 } found ? found.Roles : ["Admin"];
        return new JsonObject { ["policy"] = policy, ["roles"] = new JsonArray([.. roles.Select(r => (JsonNode)r)]) };
    }
}
