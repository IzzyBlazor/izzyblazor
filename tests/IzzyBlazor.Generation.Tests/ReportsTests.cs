using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page reports as a Pro developer uses it: tried with --sample, then on a model of theirs in the database,
/// by a linked customer, with the model's own pages there.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class ReportsTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-reports-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    static string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_reports_page_starts_with_sample_orders_and_reads_a_model_of_the_app()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--auth", "None", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "reports", "--sample").Exit);
        var sample = Izzy(app, ItemTier.Pro, "add", "page", "reports", "--sample");
        Assert.True(sample.Exit == 0, sample.Error);
        Assert.Contains("@page \"/reports/orders\"", Read(app, "Components", "Pages", "Orders", "Reports.razor"));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "reports", "--sample").Out);

        Assert.Equal(0, Izzy(app, ItemTier.Pro, "database", "add", "--provider", "sqlite").Exit);
        File.WriteAllText(Path.Combine(app, "Data", "Invoice.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Acme.Data;

            public class Client { public int Id { get; set; } [Required] public string Name { get; set; } = ""; }

            public class Invoice
            {
                public int Id { get; set; }
                public DateTime CreatedAt { get; set; }
                [Required] public string Number { get; set; } = "";
                public InvoiceState Status { get; set; }
                public int? ClientId { get; set; }
                public Client? Client { get; set; }
                public DateTime IssuedAt { get; set; }
                [DataType(DataType.Currency)] public decimal Total { get; set; }
            }

            public enum InvoiceState { Draft, Sent, Paid }
            """);
        Assert.Contains("DbSet<Invoice>", Izzy(app, ItemTier.Pro, "add", "page", "reports", "Invoice").Error);
        var context = Path.Combine(app, "Data", "AppDbContext.cs");
        var text = File.ReadAllText(context);
        File.WriteAllText(context, text[..text.LastIndexOf('}')] + "    public DbSet<Client> Clients => Set<Client>();\n    public DbSet<Invoice> Invoices => Set<Invoice>();\n}\n");
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "add", "crud", "Invoice", "--mode", "pages").Exit);

        // A form asks for the models first: what each option takes, with izzy's own pick, or why a model can't have a report.
        var models = System.Text.Json.Nodes.JsonNode.Parse(Izzy(app, ItemTier.Pro, "show", "page", "reports", "--json").Out)!["models"]!.AsArray();
        string Options(string field) => models.Single(m => (string)m!["name"]! == "Invoice")![field] is { } o
            ? string.Join(" ", o["choices"]!.AsArray().Select(c => (string)c!["name"]!)) + " -> " + (string)o["default"]! : "";
        Assert.Equal(("CreatedAt IssuedAt -> IssuedAt", "Total -> Total", "Number Status Client -> Status"), (Options("date"), Options("amount"), Options("by")));
        Assert.Contains("no date", (string)models.Single(m => (string)m!["name"]! == "Client")!["note"]!);

        var made = Izzy(app, ItemTier.Pro, "add", "page", "reports", "Invoice", "--by", "Client");
        Assert.True(made.Exit == 0, made.Error);
        // The date it was issued, not when its row was made.
        Assert.Contains("by IssuedAt, adds up Total, and breaks them down by Client", made.Error);
        Assert.Contains("GroupBy(x => x.Client!.Name)", Read(app, "Data", "InvoiceReport.cs"));
        var page = Read(app, "Components", "Pages", "Invoices", "Reports.razor");
        Assert.Contains("Select=\"f-client\"", page);
        // The figures and the chart over time follow the bar selected too.
        Assert.Contains("DaysAsync(start, today, by)", page);
        Assert.Contains("RowHref=\"@(x => $\"invoices/{x.Id}\")\"", page);
        Assert.Contains("Href=\"reports/invoices\"", Read(app, "Components", "Layout", "MainLayout.razor"));
        // A run again keeps what it was given.
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "reports", "Invoice").Out);

        // Moved to PostgreSQL, which refuses a time with no zone: one interceptor, for the pages there and any made after.
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "database", "set", "--provider", "postgres").Exit);
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "add", "crud", "Invoice", "--name", "Billing", "--mode", "pages").Exit);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(Read(app, "Program.cs"), @"AddInterceptors\(new Acme\.Data\.PostgresDates\(\)\)"));

        ProjectBuild.PointAtRepo(app);
        await ProjectBuild.BuildAsync(app, "reports");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
