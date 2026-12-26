using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add crud as a free account has it: the grid page, in the starter with accounts, for a model in its DbContext
/// (the EF store, behind login) and one named like a type the pages use (Task), with a second set of pages for
/// Customer over the same store. They build together, and a second run changes nothing. The list, detail and form pages are Pro; a key people type needs them.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class CrudTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-crud-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        // A free account: crud's grid comes with one, its Pages mode is Pro.
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: ItemTier.Account).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [AccountFact]
    public async Task The_free_grid_builds_for_two_models_and_pages_are_Pro()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Acme", "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Directory.CreateDirectory(Path.Combine(app, "Models"));
        File.WriteAllText(Path.Combine(app, "Models", "Models.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Acme.Models;

            public enum CustomerStatus { Active, Trial, Churned }

            public abstract class Entity
            {
                public int Id { get; set; }
            }

            public class Customer : Entity
            {
                [Required, StringLength(40)] public string FirstName { get; set; } = "";
                [Required, StringLength(40)] public string LastName { get; set; } = "";
                [Required, EmailAddress] public string Email { get; set; } = "";
                public CustomerStatus? Status { get; set; }
                public decimal LifetimeValue { get; set; }
                public DateOnly Joined { get; set; }
                public bool Newsletter { get; set; }
                public List<Invoice> Invoices { get; set; } = [];
            }

            public enum Priority { Low, Normal, High }

            public class Task
            {
                public int Id { get; set; }
                public string Title { get; set; } = "";
                public Priority Priority { get; set; }
                public DateOnly? Due { get; set; }
            }

            public class Invoice
            {
                [Key, StringLength(20)] public string Number { get; set; } = "";
                public DateOnly Issued { get; set; }
                public decimal Total { get; set; }
            }
            """);
        var context = Path.Combine(app, "Data", "ApplicationDbContext.cs");
        File.WriteAllText(context, File.ReadAllText(context).Replace(
            "IdentityDbContext<ApplicationUser>(options)\n{\n}",
            "IdentityDbContext<ApplicationUser>(options)\n{\n    public DbSet<Acme.Models.Customer> Customers => Set<Acme.Models.Customer>();\n}"));

        // A form asks for the defaults add crud would pick for the model in this app, to show before it runs.
        var described = System.Text.Json.Nodes.JsonNode.Parse(Izzy(app, "add", "crud", "Customer", "--help", "--json").Out)!;
        var form = described["parameters"]!["properties"]!;
        Assert.Equal(("Customers", "Ef", "ApplicationDbContext", true),
            ((string)form["Name"]!["default"]!, (string)form["Store"]!["default"]!, (string)form["Context"]!["default"]!, (bool)form["Authorize"]!["default"]!));
        // And which models it can have pages for: Invoice's key is typed, so only the Pro pages.
        Assert.Equal("Customer: Grid Pages; Invoice: Pages; Task: Grid Pages", string.Join("; ", described["models"]!.AsArray()
            .Select(m => $"{m!["name"]}: {string.Join(' ', m["modes"]!.AsArray().Select(x => (string)x!))}")));

        var customers = Izzy(app, "add", "crud", "Customer");
        Assert.True(customers.Exit == 0, customers.Error);
        // A free account: a list of linked records, as a picker, is Pro's.
        Assert.Contains("Invoices isn't shown: pickers and lists of linked records are in IzzyBlazor Pro.", customers.Error);
        // A second set of pages for Customer shares its store and export, so only its own pages are new.
        Assert.Contains("every set of a model's pages shares its store: use --store ef.", Izzy(app, "add", "crud", "Customer", "--name", "Leads", "--store", "memory").Error);
        // With --filter-style both: the search and status in a bar, the other columns that can filter in their headers.
        var clients = Izzy(app, "add", "crud", "Customer", "--name", "Clients", "--filter-style", "both");
        Assert.True(clients.Exit == 0, clients.Error);
        Assert.Equal("Created Components/Pages/Clients/Index.razor", clients.Out.Split('\n')[0].Trim());
        var clientsPage = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Clients", "Index.razor"));
        Assert.Contains("<FilterSelect Name=\"status\"", clientsPage);
        Assert.Matches("Title=\"Lifetime value\"[^>]* Sortable Filterable FilterOperators=\"\\[FilterOperator.Between\\]\"", clientsPage);
        // Task's page says where it goes and how it runs, as a page from izzy add page does: its folder, its layout,
        // a circuit, and no link in the nav.
        var tasks = Izzy(app, "add", "crud", "Task", "--folder", "Components/Pages/Admin", "--layout", "MainLayout", "--render", "InteractiveServer", "--nav", "false");
        Assert.True(tasks.Exit == 0, tasks.Error);
        Assert.Contains("Add --store http (Pro)", Izzy(app, "add", "crud", "Task", "--name", "Chores", "--render", "webassembly").Error);
        // An address another page has is refused before anything is written, and the form says so first.
        var clash = Izzy(app, "add", "crud", "Customer", "--name", "Jobs", "--route", "tasks");
        Assert.Equal(1, clash.Exit);
        Assert.Contains("/tasks is already the route of Components/Pages/Admin/Tasks/Index.razor. Choose another --route.", clash.Error);
        File.WriteAllText(Path.Combine(app, "Components", "Pages", "Billing.razor"), "@page \"/invoices\"\n");
        File.WriteAllText(Path.Combine(app, "Components", "Pages", "Bill.razor"), "@page \"/invoices/{Id:int}\"\n");
        var invoice = System.Text.Json.Nodes.JsonNode.Parse(Izzy(app, "add", "crud", "Invoice", "--help", "--json").Out)!["models"]!.AsArray().Single(m => (string)m!["name"]! == "Invoice")!;
        Assert.Contains("/invoices is already the route of Components/Pages/Billing.razor: set Route to another address.", (string)invoice["note"]!);
        // Every address the pages would have, by mode: the record's page is Pages mode's.
        Assert.Equal("/invoices Billing.razor Pages; /invoices/{id} Bill.razor Pages", string.Join("; ", invoice["routeTaken"]!.AsArray()
            .Select(t => $"{t!["route"]} {Path.GetFileName((string)t["file"]!)} {string.Join(' ', t["modes"]!.AsArray().Select(x => (string)x!))}")));
        File.Delete(Path.Combine(app, "Components", "Pages", "Billing.razor"));
        File.Delete(Path.Combine(app, "Components", "Pages", "Bill.razor"));
        Assert.Contains("--mode pages (Pro)", Izzy(app, "add", "crud", "Invoice").Error);
        Assert.Equal(3, Izzy(app, "add", "crud", "Customer", "--mode", "pages").Exit);

        var program = File.ReadAllText(Path.Combine(app, "Program.cs"));
        Assert.Contains("AddScoped<Acme.Data.ICustomerStore, Acme.Data.EfCustomerStore>()", program);
        Assert.Contains("[Microsoft.AspNetCore.Authorization.Authorize]", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Customers", "Index.razor")));
        Assert.False(File.Exists(Path.Combine(app, "Components", "Pages", "Customers", "Edit.razor")));
        // The model named Task is TaskItem in its pages, so Task stays System's.
        var tasksPage = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Admin", "Tasks", "Index.razor")).ReplaceLineEndings("\n");
        Assert.Contains("@using TaskItem = global::Acme.Models.Task", tasksPage);
        Assert.StartsWith("@page \"/tasks\"\n@rendermode InteractiveServer\n@layout MainLayout\n", tasksPage);
        var nav = File.ReadAllText(Path.Combine(app, "Components", "Layout", "MainLayout.razor"));
        Assert.Contains("Href=\"customers\"", nav);
        Assert.DoesNotContain("Href=\"tasks\"", nav);
        Assert.Contains("Nothing to change", Izzy(app, "add", "crud", "Customer").Out);
        Assert.Equal(3, Izzy(app, "add", "page", "details", "Customer").Exit);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Acme with crud grids for Customer and Task");
    }

    [AccountFact]
    public async Task A_sample_needs_no_model_and_no_database()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Acme", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        var project = File.ReadAllText(Path.Combine(app, "Acme.csproj"));

        var made = Izzy(app, "add", "crud", "--sample");
        Assert.True(made.Exit == 0, made.Error);
        Assert.Contains("write a class that implements ICustomerStore", made.Error);
        Assert.Contains("AddSingleton<Acme.Data.ICustomerStore, Acme.Data.MemoryCustomerStore>()", File.ReadAllText(Path.Combine(app, "Program.cs")));
        Assert.Contains("CustomerSamples.All()", File.ReadAllText(Path.Combine(app, "Data", "MemoryCustomerStore.cs")));
        Assert.Equal(project, File.ReadAllText(Path.Combine(app, "Acme.csproj")));

        // The model is the developer's once made: a run again leaves it as they have it, with or without --sample.
        var model = Path.Combine(app, "Data", "Customer.cs");
        File.WriteAllText(model, File.ReadAllText(model).Replace("A sample customer", "Our customer"));
        Assert.Contains("Nothing to change", Izzy(app, "add", "crud", "--sample").Out);
        Assert.Contains("Nothing to change", Izzy(app, "add", "crud", "Customer").Out);

        // A store of the developer's own takes the memory store's place, and later pages use it.
        var program = Path.Combine(app, "Program.cs");
        File.WriteAllText(Path.Combine(app, "Data", "ApiCustomerStore.cs"), File.ReadAllText(Path.Combine(app, "Data", "MemoryCustomerStore.cs")).Replace("MemoryCustomerStore", "ApiCustomerStore"));
        File.Delete(Path.Combine(app, "Data", "MemoryCustomerStore.cs"));
        File.WriteAllText(program, File.ReadAllText(program).Replace("MemoryCustomerStore", "ApiCustomerStore"));
        var second = Izzy(app, "add", "crud", "Customer", "--name", "Clients");
        Assert.True(second.Exit == 0, second.Error);
        Assert.Contains("ApiCustomerStore>()", File.ReadAllText(program));
        Assert.False(File.Exists(Path.Combine(app, "Data", "MemoryCustomerStore.cs")));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Acme with sample customers");

        // It takes no model, and an app's own Customer is never touched.
        Assert.Contains("--sample brings its own model", Izzy(app, "add", "crud", "Customer", "--sample").Error);
        File.Delete(Path.Combine(app, "Data", "CustomerSamples.cs"));
        var refused = Izzy(app, "add", "crud", "--sample");
        Assert.Equal(1, refused.Exit);
        Assert.Contains("Acme has a Customer already (Data/Customer.cs)", refused.Error);
    }

    [AccountFact]
    public async Task With_Pro_the_http_store_puts_the_pages_in_the_client_project_over_an_api()
    {
        // An app whose pages run in the browser: crud refuses it, but for the Http store.
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--interactivity", "WebAssembly", "--all-interactive", "true", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        Directory.CreateDirectory(Path.Combine(app, "Shop.Client", "Models"));
        File.WriteAllText(Path.Combine(app, "Shop.Client", "Models", "Product.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Shop.Client.Models;

            public enum Stock { InStock, Low, Out }

            public class Product
            {
                public int Id { get; set; }
                [Required, StringLength(60)] public string Name { get; set; } = "";
                public Stock Stock { get; set; }
                public decimal Price { get; set; }
                public DateOnly Added { get; set; }
            }
            """);
        Assert.Contains("--store http (Pro)", Izzy(app, "add", "crud", "Product").Error);
        Assert.Equal(3, Izzy(app, "add", "crud", "Product", "--store", "http").Exit);

        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(["add", "crud", "Product", "--store", "http"]);
        Assert.True(exit == 0, error.ToString());

        Assert.True(File.Exists(Path.Combine(app, "Shop.Client", "Pages", "Products", "Index.razor")));
        Assert.Contains("AddScoped<Shop.Client.Data.IProductStore, Shop.Client.Data.HttpProductStore>()", File.ReadAllText(Path.Combine(app, "Shop.Client", "Program.cs")));
        var program = File.ReadAllText(Path.Combine(app, "Shop", "Program.cs"));
        Assert.Contains("AddSingleton<Shop.Client.Data.IProductStore, Shop.Data.MemoryProductStore>()", program);
        Assert.Contains("Shop.Data.ProductApi.Map(app);", program);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(Path.Combine(app, "Shop"), "Shop, a WebAssembly app with a crud grid over HTTP");
    }

    [AccountFact]
    public async Task With_Pro_pulled_tables_get_pages_for_several_models_with_picked_columns()
    {
        // Database-first as a team does it: two related tables beside the app's accounts, pulled, then pages for both
        // in one run with the order's columns picked, a read-only grid of orders beside them, and a record's page and a
        // list made one at a time (izzy add page details|list).
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        Cli.Database.UseSystemSqlite();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(app, "Data", "app.db")};Pooling=False"))
        {
            db.Open();
            using var create = db.CreateCommand();
            create.CommandText = "CREATE TABLE Customers (CustomerId INTEGER PRIMARY KEY, CompanyName TEXT NOT NULL, City TEXT);"
                + "CREATE TABLE Orders (OrderId INTEGER PRIMARY KEY, CustomerId INTEGER NOT NULL REFERENCES Customers ON DELETE CASCADE, Placed TEXT NOT NULL, ShipName TEXT, Notes TEXT);";
            create.ExecuteNonQuery();
        }
        (int Exit, string Error) Pro(params string[] args)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(args), error.ToString());
        }
        Assert.Equal(0, Pro("database", "pull", "--table", "Customers", "--table", "Orders").Exit);
        // Each model's own address and words, as the IDE's tab per model gives them.
        var run = Pro("add", "crud", "Customer", "Order", "--mode", "pages", "--fields", "Order=Customer,Placed,ShipName", "--icon", "Customer=Users",
            "--search", "Customer=none", "--filters", "Order=Customer", "--route", "Order=sales/orders", "--plural", "Customer=Clients");
        Assert.True(run.Exit == 0, run.Error);
        var grid = Pro("add", "crud", "Order", "--name", "OrderList", "--actions", "view");
        Assert.True(grid.Exit == 0, grid.Error);

        // The order's pages show what was picked; the customer's page lists its orders, linked to their pages.
        // The order list's bar picks its customer; the customer list has no search, as asked.
        Assert.Contains("<FilterCombobox TValue=\"int?\" Name=\"customerid\"", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Orders", "Index.razor")));
        Assert.DoesNotContain("<FilterSearch", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Customers", "Index.razor")));
        var orderForm = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Orders", "Edit.razor"));
        Assert.Contains("Search=\"FindCustomer\"", orderForm);
        Assert.DoesNotContain("Model.Notes", orderForm);
        Assert.Contains("sales/orders/{x.OrderId}", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Customers", "Details.razor")));
        // The read-only grid filters orders by customer in the column's header, from the customers' names.
        var orderGrid = File.ReadAllText(Path.Combine(app, "Components", "Pages", "OrderList", "Index.razor"));
        Assert.DoesNotContain("OnSave", orderGrid);
        Assert.Contains("FilterBy=\"x => x.Customer!.CompanyName\" Filterable FilterValues=\"CustomerValues\"", orderGrid);
        var items = File.ReadAllText(Path.Combine(app, ".izzy", "items.json"));
        Assert.Contains("\"Placed\"", items);
        // Each model's nav icon: the one picked, else Rows3.
        var nav = File.ReadAllText(Path.Combine(app, "Components", "Layout", "MainLayout.razor"));
        Assert.Contains("<NavItem Href=\"customers\" Icon=\"Lucide.Users\">Clients</NavItem>", nav);
        Assert.Contains("<NavItem Href=\"sales/orders\" Icon=\"Lucide.Rows3\">", nav);

        // One of Pages mode's pages alone: a record's page made first links to a list that isn't made yet, with a TODO
        // in the page and a note. The list made after says the TODO can go, and is a list to read.
        var details = Pro("add", "page", "details", "Order", "--name", "Shipments");
        Assert.True(details.Exit == 0, details.Error);
        Assert.Contains("links to the shipments list (/shipments), which isn't made yet:", details.Error);
        Assert.Contains("izzy add page list Order --name Shipments makes it.", details.Error);
        Assert.Contains("@* TODO: This page links to the shipments list (/shipments)", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Shipments", "Details.razor")));
        var list = Pro("add", "page", "list", "Order", "--name", "Shipments");
        Assert.True(list.Exit == 0, list.Error);
        Assert.Contains("Shipments/Details.razor has a TODO about the shipments list, which this run makes: delete it.", list.Error);
        Assert.DoesNotContain("shipments/new", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Shipments", "Index.razor")));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Shop, pages for two pulled tables, a read-only grid, and a list and record's page made one at a time");
    }

    [AccountFact]
    public async Task With_Pro_pulled_tables_get_pages_over_Dapper()
    {
        // The same two tables pulled for Dapper, with no context: each model names its table, crud takes the Dapper
        // store without being told, its SQL joins the order's customer, and the data source is registered once.
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        Cli.Database.UseSystemSqlite();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(app, "Data", "app.db")};Pooling=False"))
        {
            db.Open();
            using var create = db.CreateCommand();
            create.CommandText = "CREATE TABLE Customers (CustomerId INTEGER PRIMARY KEY, CompanyName TEXT NOT NULL, City TEXT);"
                + "CREATE TABLE Orders (OrderId INTEGER PRIMARY KEY, CustomerId INTEGER NOT NULL REFERENCES Customers, Placed TEXT NOT NULL, ShipName TEXT);";
            create.ExecuteNonQuery();
        }
        (int Exit, string Error) Pro(params string[] args)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(args), error.ToString());
        }
        // IzzyBlazor.Dapper comes out with this repo's release: referenced here as pull would, then pointed at the repo.
        var csproj = Path.Combine(app, "Shop.csproj");
        File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("<PackageReference Include=\"IzzyBlazor\"",
            $"<PackageReference Include=\"IzzyBlazor.Dapper\" Version=\"{Generator.IzzyBlazorVersion}\" />\n    <PackageReference Include=\"IzzyBlazor\""));
        var pull = Pro("database", "pull", "--store", "dapper", "--table", "Customers", "--table", "Orders");
        Assert.True(pull.Exit == 0, pull.Error);
        Assert.Contains("[Table(\"Orders\")]", File.ReadAllText(Path.Combine(app, "Data", "Generated", "Order.cs")));
        Assert.Equal(["Customer.cs", "Order.cs"], Directory.GetFiles(Path.Combine(app, "Data", "Generated")).Select(Path.GetFileName).Order());
        // With the audit log, the Dapper stores record their own changes (the interceptor sees only EF Core's saves).
        var log = Pro("add", "page", "audit-log");
        Assert.True(log.Exit == 0, log.Error);
        var run = Pro("add", "crud", "Customer", "Order", "--mode", "pages");
        Assert.True(run.Exit == 0, run.Error);

        var orders = File.ReadAllText(Path.Combine(app, "Data", "DapperOrderStore.cs"));
        Assert.Contains("await audit.RecordChangeAsync(\"OrderId\", item.OrderId!, before, item);", orders);
        Assert.Contains("[Audited(", File.ReadAllText(Path.Combine(app, "Data", "Order.Audited.cs")));
        Assert.Contains("LEFT JOIN \"Customers\" AS j1 ON j1.\"CustomerId\" = x.\"CustomerId\"", orders);
        Assert.Contains("RETURNING \"OrderId\"", orders);
        var program = File.ReadAllText(Path.Combine(app, "Program.cs"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(program, "AddSqlDataSource\\(\"DefaultConnection\""));
        Assert.Contains("Shop.Data.DapperCustomerStore>()", program);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Shop, pages for two tables pulled for Dapper");
    }

    [AccountFact]
    public async Task With_Pro_tables_pulled_for_Dapper_get_browser_pages_over_the_API()
    {
        // An app whose pages run in the browser: the models for Dapper go to the .Client project, and crud's pages
        // there call an API with the Dapper store behind it, with no --store given. With the audit log, its
        // attributes go to the .Client project too, so the models there are logged.
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--interactivity", "WebAssembly", "--all-interactive", "true", "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        Cli.Database.UseSystemSqlite();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(app, "Shop", "Data", "app.db")};Pooling=False"))
        {
            db.Open();
            using var create = db.CreateCommand();
            create.CommandText = "CREATE TABLE Customers (CustomerId INTEGER PRIMARY KEY, CompanyName TEXT NOT NULL, City TEXT);"
                + "CREATE TABLE Orders (OrderId INTEGER PRIMARY KEY, CustomerId INTEGER NOT NULL REFERENCES Customers, Placed TEXT NOT NULL, ShipName TEXT);";
            create.ExecuteNonQuery();
        }
        (int Exit, string Error) Pro(params string[] args)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(args), error.ToString());
        }
        var csproj = Path.Combine(app, "Shop", "Shop.csproj");
        File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("<PackageReference Include=\"IzzyBlazor\"",
            $"<PackageReference Include=\"IzzyBlazor.Dapper\" Version=\"{Generator.IzzyBlazorVersion}\" />\n    <PackageReference Include=\"IzzyBlazor\""));
        var pull = Pro("database", "pull", "--store", "dapper", "--table", "Customers", "--table", "Orders");
        Assert.True(pull.Exit == 0, pull.Error);
        Assert.True(File.Exists(Path.Combine(app, "Shop.Client", "Data", "Generated", "Order.cs")));
        var log = Pro("add", "page", "audit-log");
        Assert.True(log.Exit == 0, log.Error);
        Assert.True(File.Exists(Path.Combine(app, "Shop.Client", "Auditing", "Audited.cs")));
        var run = Pro("add", "crud", "Customer", "Order", "--mode", "pages");
        Assert.True(run.Exit == 0, run.Error);

        Assert.True(File.Exists(Path.Combine(app, "Shop.Client", "Pages", "Orders", "Edit.razor")));
        var program = File.ReadAllText(Path.Combine(app, "Shop", "Program.cs"));
        Assert.Contains("AddScoped<Shop.Client.Data.IOrderStore, Shop.Data.DapperOrderStore>()", program);
        Assert.Contains("Shop.Data.OrderApi.Map(app);", program);
        Assert.Contains("DataFields.Of<", File.ReadAllText(Path.Combine(app, "Shop", "Data", "DapperOrderStore.cs")));
        Assert.Contains("await audit.RecordChangeAsync(", File.ReadAllText(Path.Combine(app, "Shop", "Data", "DapperOrderStore.cs")));
        Assert.Contains("[Audited(", File.ReadAllText(Path.Combine(app, "Shop.Client", "Data", "Order.Audited.cs")));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(Path.Combine(app, "Shop"), "Shop, browser pages over an API with Dapper behind it");
    }

    [AccountFact]
    public async Task With_Pro_a_list_has_views_and_bulk_actions()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        File.WriteAllText(Path.Combine(app, "Data", "Order.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Shop.Data;

            public enum OrderStatus { New, Picking, [Display(Name = "On hold")] OnHold, Shipped }

            public class Order
            {
                public int Id { get; set; }
                [Required, StringLength(20)] public string Number { get; set; } = "";
                public OrderStatus Status { get; set; }
                public string? AssigneeId { get; set; }
                public ApplicationUser? Assignee { get; set; }
                public bool Rush { get; set; }
            }
            """);
        var context = Path.Combine(app, "Data", "ApplicationDbContext.cs");
        File.WriteAllText(context, File.ReadAllText(context).ReplaceLineEndings("\n").Replace(
            "IdentityDbContext<ApplicationUser>(options)\n{\n}",
            "IdentityDbContext<ApplicationUser>(options)\n{\n    public DbSet<Order> Orders => Set<Order>();\n}"));
        (int Exit, string Out, string Error) Pro(params string[] args)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(args), output.ToString(), error.ToString());
        }

        Assert.Contains("Status takes New, Picking, OnHold, Shipped.", Pro("add", "crud", "Order", "--mode", "pages", "--views", "Late=Status:Late").Error);
        Assert.Contains("goes with the list of --mode pages", Pro("add", "crud", "Order", "--views", "Status").Error);
        Assert.Equal(3, Izzy(app, "add", "crud", "Order", "--views", "Status").Exit);
        // Alone it was left out of the pages without a word, and anyone could delete.
        Assert.Contains("needs --edit-policy", Pro("add", "crud", "Order", "--mode", "pages", "--delete-policy", "Admins").Error);

        var made = Pro("add", "crud", "Order", "--mode", "pages", "--views", "Yours=Assignee:me Status:New+OnHold,Unassigned=Assignee:none,All", "--bulk", "Status,Assignee,Rush,Delete");
        Assert.True(made.Exit == 0, made.Error);
        var page = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Orders", "Index.razor"));
        Assert.Contains("\"yours\" => Filter.All(Filter.Where(\"assigneeid\", FilterOperator.Equals, _me), Filter.In(\"status\", [\"New\", \"OnHold\"])),", page);
        // A run again keeps them.
        Assert.Contains("Nothing to change", Pro("add", "crud", "Order", "--mode", "pages").Out);
        // A tab for each status, and bulk actions only for those a policy lets edit.
        var second = Pro("add", "crud", "Order", "--name", "Dispatch", "--mode", "pages", "--views", "Status", "--bulk", "Status", "--edit-policy", "Clerks");
        Assert.True(second.Exit == 0, second.Error);
        var dispatch = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Dispatch", "Index.razor"));
        Assert.Contains("(\"on-hold\", \"On hold\"),", dispatch);
        Assert.Contains("if (set.Change is not null && _canEdit", dispatch);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Shop with order views and bulk actions");
    }

    [AccountFact]
    public async Task With_Pro_a_list_has_a_board_that_asks_for_reasons()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        Directory.CreateDirectory(Path.Combine(app, "Data"));
        File.WriteAllText(Path.Combine(app, "Data", "Job.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Shop.Data;

            public enum Stage { None, New, [Display(Name = "On hold")] OnHold, Done }
            public enum Reason { Repair, Upgrade }

            public class Job
            {
                public int Id { get; set; }
                [Required, StringLength(80)] public string Name { get; set; } = "";
                public Stage? Stage { get; set; }
                public DateOnly? Due { get; set; }
                public decimal Total { get; set; }
                public bool Rush { get; set; }
                public TimeOnly Starts { get; set; }
                public Reason Reason { get; set; }
                [StringLength(200)] public string? HoldReason { get; set; }
            }
            """);
        (int Exit, string Out, string Error) Pro(params string[] args)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(args), output.ToString(), error.ToString());
        }

        Assert.Equal(3, Izzy(app, "add", "crud", "Job", "--board", "Stage").Exit);
        Assert.Contains("Its choices: Stage, Reason.", Pro("add", "crud", "Job", "--mode", "pages", "--board", "Name").Error);
        Assert.Contains("add --board", Pro("add", "crud", "Job", "--mode", "pages", "--board-ask", "OnHold:HoldReason").Error);
        Assert.Contains("Job has no column Why", Pro("add", "crud", "Job", "--mode", "pages", "--board", "Stage", "--board-ask", "OnHold:Why").Error);

        var made = Pro("add", "crud", "Job", "--mode", "pages", "--board", "Stage", "--board-ask", "OnHold:HoldReason", "--board-card", "Total,Due,Rush,Starts,Reason");
        Assert.True(made.Exit == 0, made.Error);
        var page = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Jobs", "Index.razor"));
        Assert.Contains("(\"none\", \"Not set\"),", page);
        Assert.Contains("new(\"OnHold\", \"On hold\", \"Hold reason\", 200),", page);
        // A run again keeps it.
        Assert.Contains("Nothing to change", Pro("add", "crud", "Job", "--mode", "pages").Out);
        // A form offers what each option takes, and shows what the pages were made with.
        var model = System.Text.Json.Nodes.JsonNode.Parse(Pro("add", "crud", "Job", "--help", "--json").Out)!["models"]!.AsArray().Single(m => (string)m!["name"]! == "Job")!;
        string Can(string use) => string.Join(' ', model["columns"]!.AsArray().Where(c => c![use] is { } v && v.ToString() is not "false").Select(c => (string)c!["name"]!));
        Assert.Equal(("Stage Rush Reason", "Stage Reason", "Name HoldReason", "Name Stage Due Reason HoldReason"), (Can("bulk"), Can("board"), Can("boardReason"), Can("importKey")));
        Assert.Equal("None=None New=New OnHold=On hold Done=Done", string.Join(' ', model["columns"]!.AsArray().Single(c => (string)c!["name"]! == "Stage")!["values"]!.AsArray().Select(v => $"{v!["name"]}={v["label"]}")));
        Assert.Equal(("Pages", "Stage", "OnHold:HoldReason"), ((string)model["made"]!["mode"]!, ((string)model["made"]!["board"]!).Split(':')[0], (string)model["made"]!["boardAsk"]![0]!));
        // Some columns, filters in the headers and no editing: a board to look at.
        var second = Pro("add", "crud", "Job", "--name", "Queue", "--mode", "pages", "--board", "Stage:none+Done+New", "--filter-style", "header", "--actions", "view");
        Assert.True(second.Exit == 0, second.Error);
        var queue = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Queue", "Index.razor"));
        Assert.DoesNotContain("MoveAsync", queue);
        Assert.Contains("(\"none\", \"Not set\"),", queue);
        Assert.DoesNotContain("\"On hold\"),", queue);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Shop with a board");
    }

    [AccountFact]
    public async Task With_Pro_a_list_imports_a_csv_file()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Shop", "--no-restore").Exit);
        var app = Path.Combine(_work, "Shop");
        Assert.Equal(0, Izzy(app, "add", "crud", "--sample").Exit);
        (int Exit, string Out, string Error) Pro(params string[] args)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), app, output, error, proRoot: ProjectBuild.PrivateCatalog).Run(args), output.ToString(), error.ToString());
        }

        Assert.Equal(3, Izzy(app, "add", "crud", "Customer", "--import", "Email").Exit);
        Assert.Contains("LifetimeValue can't tell one record from another", Pro("add", "crud", "Customer", "--import", "LifetimeValue").Error);

        // Added to pages someone has changed: their changes stay.
        var store = Path.Combine(app, "Data", "MemoryCustomerStore.cs");
        File.AppendAllText(store, "// Ours.\n");
        var made = Pro("add", "crud", "Customer", "--import", "Email");
        Assert.True(made.Exit == 0, made.Error);
        var changed = File.ReadAllText(store);
        Assert.EndsWith("// Ours.\n", changed);
        Assert.Contains("Task<bool> ImportAsync(", changed);
        Assert.Contains("customers/import", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Customers", "Index.razor")));

        // Another set of the model's pages finds a record by two fields.
        File.WriteAllText(store, changed.Replace("// Ours.\n", ""));
        var second = Pro("add", "crud", "Customer", "--name", "Members", "--mode", "pages", "--import", "Status+LastName");
        Assert.True(second.Exit == 0, second.Error);
        Assert.Contains("Match = [\"Status\", \"LastName\"]", File.ReadAllText(Path.Combine(app, "Data", "MembersImport.cs")));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Shop with imports");
    }

    public void Dispose() => Directory.Delete(_work, recursive: true);
}
