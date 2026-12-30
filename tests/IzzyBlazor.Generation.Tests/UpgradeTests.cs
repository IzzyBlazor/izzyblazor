using System.Text.Json.Nodes;
using IzzyBlazor.Cli;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// An app moved across releases that renamed and removed things: izzy upgrade lists each use in the app, --apply
/// moves its version and, with Pro, renames what has a new name in the app's files, and lists the rest by file and line. The changes are the
/// library's own, from alpha.16 to alpha.22.
/// </summary>
public sealed class UpgradeTests : IDisposable
{
    readonly string _app = Directory.CreateTempSubdirectory("izzy-upgrade-").FullName;

    (int Exit, string Out, string Error) Izzy(ItemTier access, params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        return (new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _app, output, error, access: access).Run(args), output.ToString(), error.ToString());
    }

    // An app on a release lists, for free, what it still uses that its release or one before renamed or removed:
    // a component's option, a type, and a CSS variable in its stylesheet, each with where and what replaces it.
    [Fact]
    public void Upgrade_lists_uses_of_renamed_names_in_code_and_stylesheets()
    {
        File.WriteAllText(Path.Combine(_app, "Acme.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <PackageReference Include="IzzyBlazor" Version="0.1.0-alpha.22" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_app, "Home.razor"), "<Icon Role=\"IconRole.Close\" />\n");
        Directory.CreateDirectory(Path.Combine(_app, "wwwroot"));
        File.WriteAllText(Path.Combine(_app, "wwwroot", "app.css"), ".promo { background: var(--ib-color-surface-container); }\n");

        var check = Izzy(ItemTier.Free, "upgrade", "--to", "0.1.0-alpha.22", "--json");
        Assert.Equal(0, check.Exit);
        var uses = JsonNode.Parse(check.Out)!["uses"]!.AsArray().Select(u => ((string)u!["path"]!, (int)u["line"]!, (string)u["name"]!, (string?)u["to"])).ToList();
        Assert.Contains(("Home.razor", 1, "Icon", "Purpose"), uses);
        Assert.Contains(("Home.razor", 1, "IconRole", "IconPurpose"), uses);
        Assert.Contains(("wwwroot/app.css", 1, "--ib-color-surface-container", "--ib-color-fill"), uses);
    }

    [Fact]
    public void Upgrade_moves_the_app_and_renames_what_the_releases_renamed_with_Pro()
    {
        File.WriteAllText(Path.Combine(_app, "Acme.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <PackageReference Include="IzzyBlazor" Version="0.1.0-alpha.15" />
              </ItemGroup>
            </Project>
            """);
        var page = Path.Combine(_app, "Home.razor");
        File.WriteAllText(page, """
            <Icon Role="IconRole.Close" />
            <TreeView @bind-Expanded="_open" AriaLabel="Files" />
            <Step Hidden="true" Title="One" />

            @code {
                Color _fill = Color.SurfaceContainer;
            }
            """);

        // Without --apply it is the plan, for free: the version it moves and each use, and nothing is written.
        var before = File.ReadAllText(page);
        var plan = Izzy(ItemTier.Free, "upgrade", "--to", "0.1.0-alpha.22");
        Assert.Equal(0, plan.Exit);
        Assert.Contains("Would update Acme from IzzyBlazor 0.1.0-alpha.15 to 0.1.0-alpha.22", plan.Out);
        Assert.Contains("Home.razor:1:7  Icon.Role → Purpose", plan.Out);
        Assert.Contains("Home.razor:3:7  Step.Hidden: Use Visible", plan.Out);
        Assert.Equal(before, File.ReadAllText(page));

        // Free, --apply moves the version and leaves the renames, kept for a later run.
        var moved = Izzy(ItemTier.Free, "upgrade", "--to", "0.1.0-alpha.22", "--apply", "--no-build");
        Assert.Equal(0, moved.Exit);
        Assert.Contains("Version=\"0.1.0-alpha.22\"", File.ReadAllText(Path.Combine(_app, "Acme.csproj")));
        Assert.Contains("IzzyBlazor Pro's izzy upgrade --apply makes the renames", moved.Out);
        Assert.Equal(before, File.ReadAllText(page));

        // With Pro, the renames from the release the app came from.
        var upgrade = Izzy(ItemTier.Pro, "upgrade", "--to", "0.1.0-alpha.22", "--apply", "--no-build");
        Assert.Equal(0, upgrade.Exit);
        Assert.Equal("""
            <Icon Purpose="IconPurpose.Close" />
            <TreeView @bind-ExpandedItems="_open" Label="Files" />
            <Step Hidden="true" Title="One" />

            @code {
                Color _fill = Color.Fill;
            }
            """, File.ReadAllText(page));
        Assert.Contains("Home.razor:3:7  Step.Hidden: Use Visible", upgrade.Out);
        Assert.Contains("1 to change by hand", upgrade.Out);
    }

    // A .NET 9 app in a solution folder, before it moves: the plan names its package and its izzy, the framework the
    // release needs, what pins .NET 9 outside the project (global.json, the Dockerfile, CI, EF Core), and the uses
    // of what the releases in between renamed. It writes nothing.
    [Fact]
    public void Upgrade_plan_lists_what_a_move_needs_before_it_moves()
    {
        Directory.CreateDirectory(Path.Combine(_app, "Acme"));
        Directory.CreateDirectory(Path.Combine(_app, ".config"));
        Directory.CreateDirectory(Path.Combine(_app, ".github", "workflows"));
        File.WriteAllText(Path.Combine(_app, "Acme.slnx"), "<Solution>\n  <Project Path=\"Acme/Acme.csproj\" />\n</Solution>\n");
        var csproj = Path.Combine(_app, "Acme", "Acme.csproj");
        File.WriteAllText(csproj, """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="IzzyBlazor" Version="0.1.0-alpha.15" />
                <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="9.0.0" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_app, ".config", "dotnet-tools.json"), ToolManifest.New("0.1.0-alpha.15"));
        File.WriteAllText(Path.Combine(_app, "global.json"), "{\n  \"sdk\": {\n    \"version\": \"9.0.100\"\n  }\n}\n");
        File.WriteAllText(Path.Combine(_app, "Acme", "Dockerfile"), "FROM mcr.microsoft.com/dotnet/aspnet:9.0\n");
        File.WriteAllText(Path.Combine(_app, ".github", "workflows", "ci.yml"), "jobs:\n  build:\n    steps:\n      - uses: actions/setup-dotnet@v4\n        with:\n          dotnet-version: 9.0.x\n");
        File.WriteAllText(Path.Combine(_app, "Acme", "Home.razor"), "<Icon Role=\"IconRole.Close\" />\n");
        var before = File.ReadAllText(csproj);

        Assert.Equal(3, Izzy(ItemTier.Free, "upgrade", "--plan", "--to", "0.1.0-alpha.22", "--no-restore").Exit);
        var plan = Izzy(ItemTier.Pro, "upgrade", "--plan", "--to", "0.1.0-alpha.22", "--no-restore", "--json");
        Assert.Equal(0, plan.Exit);
        var json = JsonNode.Parse(plan.Out)!;
        Assert.Equal("0.1.0-alpha.15", (string?)json["from"]);
        var packages = json["packages"]!.AsArray().Select(p => ((string)p!["id"]!, (string)p["path"]!, (string?)p["to"])).ToList();
        Assert.Contains(("IzzyBlazor", "Acme/Acme.csproj", "0.1.0-alpha.22"), packages);
        Assert.Contains(("IzzyBlazor.Cli", ".config/dotnet-tools.json", "0.1.0-alpha.22"), packages);
        var framework = json["requires"]!.AsArray().Single(r => (string)r!["kind"]! == "framework")!;
        Assert.Equal("net10.0", (string?)framework["name"]);
        Assert.False((bool)framework["met"]!);
        Assert.Equal("net9.0", (string?)framework["have"]![0]!["value"]);
        var needsYou = json["needsYou"]!.AsArray().Select(n => ((string)n!["kind"]!, (string?)n["path"])).ToList();
        Assert.Equal([("global.json", "global.json"), ("docker", "Acme/Dockerfile"), ("ci", ".github/workflows/ci.yml"), ("package", "Acme/Acme.csproj")], needsYou);
        Assert.Equal(["hosting", "restore"], json["unchecked"]!.AsArray().Select(u => (string)u!["kind"]!));
        Assert.Contains(json["uses"]!.AsArray(), u => (string)u!["name"]! == "Icon" && (string?)u["to"] == "Purpose");
        Assert.Equal(before, File.ReadAllText(csproj));
    }

    // izzy upgrade tells an app to change every use of a name in this list, so a component or option that still
    // exists is never in it, such as one whose default changed.
    [Fact]
    public void Nothing_that_still_exists_is_listed_as_renamed_or_removed()
    {
        JsonNode Read(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(ProjectBuild.RepoRoot, "site", "IzzyBlazor.Site", "Api", file)))!;
        var api = Read("released.api.json");
        IEnumerable<string> Members(JsonNode of) => new[] { "properties", "events" }.SelectMany(k => of[k]?.AsArray() ?? []).Select(m => (string)m!["name"]!);
        var bases = api["bases"]!.AsArray().ToDictionary(b => (string)b!["name"]!, b => Members(b!).ToList());
        var components = api["components"]!.AsArray().ToDictionary(c => (string)c!["name"]!,
            c => Members(c!).Concat(c!["bases"]!.AsArray().SelectMany(b => bases.GetValueOrDefault((string)b!) ?? [])).ToHashSet());
        Assert.Contains("PaddingTop", components["Card"]);
        Assert.Empty(Read("changes.json")["releases"]!.AsArray().SelectMany(r => r!["changes"]!.AsArray())
            .Where(c => (string)c!["of"]! == "component" && components.TryGetValue((string)c["name"]!, out var has)
                && (c["member"] is null || has.Contains((string)c["member"]!)))
            .Select(c => $"{c!["name"]}.{c["member"]}"));
    }

    // The record of what each release needs: its newest entry is what the library is built with.
    [Fact]
    public void Requirements_record_matches_the_library()
    {
        string Read(string path) => File.ReadAllText(Path.Combine(ProjectBuild.RepoRoot, path));
        var props = Read("Directory.Build.props");
        // The newest entry: the release in the making lists what it will need before Directory.Build.props says its version.
        var record = Read("site/IzzyBlazor.Site/Api/requirements.json");
        var newest = (string)System.Text.Json.Nodes.JsonNode.Parse(record)!["releases"]!.AsArray()[^1]!["version"]!;
        var needs = Requirement.For(record, newest)!;
        Assert.Equal(System.Text.RegularExpressions.Regex.Match(props, "<TargetFramework>([^<]+)</TargetFramework>").Groups[1].Value, needs.Framework);
        var core = System.Text.RegularExpressions.Regex.Matches(Read("src/IzzyBlazor.Core/IzzyBlazor.Core.csproj"), """<PackageReference Include="([^"]+)" Version="([^"]+)" />""")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value));
        Assert.Equal(core.Order(), needs.Packages.Select(p => (p.Id, p.Version)).Order());
    }

    public void Dispose() => Directory.Delete(_app, recursive: true);
}
