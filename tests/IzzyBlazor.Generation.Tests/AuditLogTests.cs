using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page audit-log as a Pro developer uses it: an app with accounts and a customer's pages gets the log, the
/// customer is logged under its name and linked to its page, sign-ins are recorded, and the app builds. A free
/// account is told it's Pro, and a second run changes nothing. The customer's page, made before the log, gets the line
/// that shows its history; pages crud makes after it log their model and show its history themselves.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class AuditLogTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-audit-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_Pro_app_logs_its_records_changes_and_sign_ins()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--auth", "Individual", "--users", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Directory.CreateDirectory(Path.Combine(app, "Models"));
        File.WriteAllText(Path.Combine(app, "Models", "Customer.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Acme.Models;

            public class Customer
            {
                public int Id { get; set; }
                [Required, StringLength(40)] public string FirstName { get; set; } = "";
                [Required, StringLength(40)] public string LastName { get; set; } = "";
                [EmailAddress] public string? Email { get; set; }
                public string? Notes { get; set; }
            }
            """);
        File.WriteAllText(Path.Combine(app, "Models", "Supplier.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Acme.Models;

            public class Supplier
            {
                public int Id { get; set; }
                [Required, StringLength(80)] public string Name { get; set; } = "";
            }
            """);
        var context = Path.Combine(app, "Data", "ApplicationDbContext.cs");
        File.WriteAllText(context, File.ReadAllText(context).Replace(
            "IdentityDbContext<ApplicationUser>(options)\n{\n}",
            "IdentityDbContext<ApplicationUser>(options)\n{\n    public DbSet<Acme.Models.Customer> Customers => Set<Acme.Models.Customer>();\n    public DbSet<Acme.Models.Supplier> Suppliers => Set<Acme.Models.Supplier>();\n}"));
        var pages = Izzy(app, ItemTier.Pro, "add", "crud", "Customer", "--mode", "pages");
        Assert.True(pages.Exit == 0, pages.Error);

        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "audit-log").Exit);
        var added = Izzy(app, ItemTier.Pro, "add", "page", "audit-log");
        Assert.True(added.Exit == 0, added.Error);
        Assert.Contains("dotnet ef migrations add AuditLog", added.Out);
        Assert.Contains("Components/Pages/Customers/Details.razor was made before the audit log: put <RecordHistory Type=\"Customer\"", added.Out);

        // The customer, named as its pages name it and linked to its page; the log's table in the accounts' context.
        Assert.Contains("[Audited(nameof(FirstName), nameof(LastName), Page = \"customers\")]\npublic class Customer", Read(app, "Models", "Customer.cs"));
        Assert.Contains("public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();", Read(app, "Data", "ApplicationDbContext.cs"));
        var program = Read(app, "Program.cs");
        Assert.Contains("builder.Services.ConfigureDbContext<ApplicationDbContext>((services, options) => options.AddInterceptors(services.GetRequiredService<AuditInterceptor>()));", program);
        Assert.Contains(".AddSignInManager<AuditingSignInManager>()", program);
        Assert.Contains("options.AddPolicy(ViewAudit, policy => policy.RequireRole(\"Admin\"));", Read(app, "Security", "Policies.cs"));
        Assert.Contains("<NavItem Href=\"admin/audit\"", Read(app, "Components", "Layout", "MainLayout.razor"));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "audit-log").Out);

        // Pages made after the log: the supplier is logged, and its page ends with its history.
        var suppliers = Izzy(app, ItemTier.Pro, "add", "crud", "Supplier", "--mode", "pages");
        Assert.True(suppliers.Exit == 0, suppliers.Error);
        Assert.Contains("[Audited(nameof(Name), Page = \"suppliers\")]\npublic class Supplier", Read(app, "Models", "Supplier.cs"));
        Assert.Contains("<RecordHistory Type=\"Supplier\" Id=\"@FormattableString.Invariant($\"{Id}\")\" />", Read(app, "Components", "Pages", "Suppliers", "Details.razor"));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Acme with the audit log");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
