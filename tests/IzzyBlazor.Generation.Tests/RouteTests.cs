using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>A page's address: its parameters when izzy writes the page, the links to it, and moving it.</summary>
[Collection(ProjectBuild.Collection)]
public sealed class RouteTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-routes-").FullName;

    (int Exit, string Out, string Error) Izzy(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, ProjectBuild.PrivateCatalog, ItemTier.Account).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string path) => File.ReadAllText(Path.Combine(_work, path)).ReplaceLineEndings("\n");

    void Write(string path, string text) => File.WriteAllText(Path.Combine(_work, path), text);

    [AccountFact]
    public void A_page_moves_with_the_links_to_it()
    {
        Assert.Equal(0, Izzy("new", "starter", "blazor", "-o", ".", "-n", "Shop", "--no-restore").Exit);
        // A new app asks for a description, and nothing else.
        var warnings = JsonNode.Parse(Izzy("app", "--json").Out)!["warningsDetail"]!.AsArray();
        Assert.Equal(("description-missing", "suggestion"), ((string)warnings.Single()!["id"]!, (string)warnings.Single()!["level"]!));

        Assert.Equal(0, Izzy("add", "page", "--name", "Orders", "--nav").Exit);
        Assert.Equal(0, Izzy("add", "page", "--name", "Order", "--route", "orders/{Id:int}/{Tab?}").Exit);
        Assert.Contains("    [Parameter] public int Id { get; set; }\n    [Parameter] public string? Tab { get; set; }\n", Read("Components/Pages/Order.razor"));
        // An address that would stop the whole app: a constraint the router doesn't know.
        Assert.Contains("no constraint string", Izzy("add", "page", "--name", "Bad", "--route", "bad/{Id:string}").Error);
        const string links = """
            @page "/links"
            @inject NavigationManager Navigation
            <Anchor Href="orders?status=open">Open orders</Anchor>
            <Anchor Href="@($"orders/{_id}/lines")">Lines</Anchor>
            <Button Href="orders/export">Export</Button>
            <Tabs Value="orders">orders</Tabs>
            <Button OnClick="@(() => Navigation.NavigateTo("orders"))">All</Button>
            @code {
                int _id = 3;
                void Go() => Navigation.NavigateTo("/orders");
                void Find(string text) => Navigation.NavigateTo("orders" + text);
                HttpRequestMessage Save() => new(HttpMethod.Put, "/orders/3");
                bool Here(string path) => path.StartsWith("/orders");
            }
            """;
        Write("Components/Pages/Links.razor", links);

        var page = JsonNode.Parse(Izzy("routes", "orders", "--json").Out)!["pages"]!.AsArray().Single()!;
        Assert.Equal([("orders", true), ("orders?status=open", true), ("orders", true), ("/orders", true), ("\"orders\" + text", false), ("/orders", false)],
            page["links"]!.AsArray().Select(l => ((string)l!["text"]!, (bool)l["sure"]!)));

        // Another page's address, and one without what the page reads from it.
        Assert.Contains("already the route of Components/Pages/Links.razor", Izzy("set", "Components/Pages/Orders.razor", "--route", "links").Error);
        Assert.Contains("The page reads {Id:int} and {Tab?}", Izzy("set", "Components/Pages/Order.razor", "--route", "sales").Error);

        var plan = JsonNode.Parse(Izzy("set", "Components/Pages/Orders.razor", "--route", "sales/orders", "--dry-run", "--json").Out)!;
        Assert.Equal(("/orders/{Id:int}/{Tab?}", "/sales/orders/{Id:int}/{Tab?}"), ((string)plan["under"]![0]!["from"]!, (string)plan["under"]![0]!["to"]!));
        Assert.Equal([11, 13], plan["unsure"]!.AsArray().Select(u => (int)u!["line"]!));
        Assert.Equal(links, Read("Components/Pages/Links.razor"));

        var moved = Izzy("set", "Components/Pages/Orders.razor", "--route", "sales/orders", "--with-pages-under");
        Assert.True(moved.Exit == 0, moved.Error);
        Assert.StartsWith("@page \"/sales/orders\"\n", Read("Components/Pages/Orders.razor"));
        Assert.StartsWith("@page \"/sales/orders/{Id:int}/{Tab?}\"\n", Read("Components/Pages/Order.razor"));
        Assert.Contains("Href=\"sales/orders\"", Read("Components/Layout/MainLayout.razor"));
        // The export's and the API's own addresses, the tab's name, the sum and the comparison stay.
        Assert.Equal(links.Replace("\"orders?", "\"sales/orders?").Replace("$\"orders/", "$\"sales/orders/").Replace("NavigateTo(\"/orders", "NavigateTo(\"/sales/orders").Replace("NavigateTo(\"orders\")", "NavigateTo(\"sales/orders\")"), Read("Components/Pages/Links.razor"));
    }

    public void Dispose() => Directory.Delete(_work, recursive: true);
}
