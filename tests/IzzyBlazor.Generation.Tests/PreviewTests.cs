using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy preview as a developer uses it: the middleware's lines written once into a starter, the personas izzy derives
/// from the app's roles and policies, and personas of their own. No build: the files are read as written.
/// </summary>
public sealed class PreviewTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-preview-").FullName;
    readonly string _secrets = Directory.CreateTempSubdirectory("izzy-secrets-").FullName;

    (int Exit, string Out, string Error) Izzy(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, proRoot: ProjectBuild.PrivateCatalog, access: ItemTier.Pro,
            userSecrets: _secrets).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string path) => File.ReadAllText(Path.Combine(_work, path)).ReplaceLineEndings("\n");

    void NewApp() => Assert.Equal(0, Izzy("new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--no-restore").Exit);

    [Fact]
    public void Preview_add_writes_the_middleware_once()
    {
        NewApp();
        // As an app made before the starters had it.
        const string provider = "Components/Account/IdentityRevalidatingAuthenticationStateProvider.cs";
        File.WriteAllText(Path.Combine(_work, "Program.cs"), Regex.Replace(Read("Program.cs"), @"^.*(izzy preview|IzzyPreview).*\n", "", RegexOptions.Multiline));
        File.WriteAllText(Path.Combine(_work, provider), Regex.Replace(Read(provider), @"^.*(izzy preview|IzzyPreview).*\n", "", RegexOptions.Multiline));
        Assert.False((bool)JsonNode.Parse(Izzy("preview", "--json").Out)!["installed"]!);

        var added = Izzy("preview", "add");
        Assert.True(added.Exit == 0, added.Error);
        var program = Read("Program.cs");
        Assert.Contains("// Development only: the VS Code preview and izzy audit --as show the app as a role or signed out (izzy preview).\nbuilder.Services.AddIzzyPreview<ApplicationUser>();\n\nvar app = builder.Build();", program);
        Assert.Contains("app.UseAuthentication();\napp.UseIzzyPreview();\n", program);
        Assert.Contains("    {\n        // A preview persona (izzy preview) isn't a signed-in account: keep it.\n        if (IzzyBlazor.IzzyPreview.IsPreview(authenticationState.User)) return true;", Read(provider));

        var again = JsonNode.Parse(Izzy("preview", "add", "--dry-run", "--json").Out)!;
        Assert.Empty(again["inserts"]!.AsArray());
        var shown = JsonNode.Parse(Izzy("preview", "--json").Out)!;
        Assert.True((bool)shown["installed"]!);
        Assert.Empty(shown["warnings"]!.AsArray());
    }

    [Fact]
    public void An_app_gets_Preview_as_with_its_login_or_with_an_upgrade()
    {
        Assert.Equal(0, Izzy("new", "starter", "blazor", "-o", ".", "-n", "Shop", "--no-restore").Exit);
        var added = Izzy("auth", "add", "individual");
        Assert.True(added.Exit == 0, added.Error);
        var shown = JsonNode.Parse(Izzy("preview", "--json").Out)!;
        Assert.True((bool)shown["installed"]!);
        Assert.True((bool)shown["accounts"]!);
        Assert.Empty(shown["warnings"]!.AsArray());

        // As an app from before the starters had it, on an older release.
        File.WriteAllText(Path.Combine(_work, "Program.cs"), Regex.Replace(Read("Program.cs"), @"^.*(izzy preview|IzzyPreview).*\n", "", RegexOptions.Multiline));
        File.WriteAllText(Path.Combine(_work, "Shop.csproj"), Regex.Replace(Read("Shop.csproj"), @"(Include=""IzzyBlazor"" Version="")[^""]+", "${1}0.1.0-alpha.36"));
        string[] upgrade = ["upgrade", "--to", Generator.IzzyBlazorVersion, "--apply", "--no-build"];
        Assert.Empty(JsonNode.Parse(Izzy([.. upgrade, "--no-preview", "--dry-run", "--json"]).Out)!["adds"]!.AsArray());
        Assert.Equal("preview", (string)JsonNode.Parse(Izzy([.. upgrade, "--dry-run", "--json"]).Out)!["adds"]![0]!["id"]!);
        var moved = Izzy(upgrade);
        Assert.True(moved.Exit == 0, moved.Error);
        Assert.True((bool)JsonNode.Parse(Izzy("preview", "--json").Out)!["installed"]!);
    }

    [Fact]
    public void Preview_lists_a_persona_for_each_role_and_policy()
    {
        NewApp();
        Assert.Equal(0, Izzy("policy", "add", "ViewRecords", "--role", "Viewer", "--description", "Can view records").Exit);
        var personas = JsonNode.Parse(Izzy("preview", "--json").Out)!["personas"]!.AsArray()
            .Select(p => ((string)p!["name"]!, (string)p["as"]!, (string)p["source"]!)).ToList();
        Assert.Equal([("Me", "me", "builtin"), ("Signed out", "signed-out", "builtin"), ("Viewer", "role:Viewer", "derived"), ("Can view records", "policy:ViewRecords", "policy")], personas);
    }

    [Fact]
    public void A_persona_of_your_own_is_added_and_removed()
    {
        NewApp();
        var added = Izzy("preview", "persona", "add", "Lead", "--role", "Sales", "--claim", "Region=West", "--user", "lead@example.com");
        Assert.True(added.Exit == 0, added.Error);
        var lead = JsonNode.Parse(Izzy("preview", "persona", "--json").Out)!["personas"]!.AsArray().Single(p => (string)p!["source"]! == "custom")!;
        Assert.Equal("persona:Lead", (string)lead["as"]!);
        Assert.Equal("West", (string)lead["claims"]!["Region"]!);
        Assert.Equal("lead@example.com", (string)lead["user"]!);

        Assert.Equal(0, Izzy("preview", "persona", "remove", "Lead").Exit);
        Assert.Empty(JsonNode.Parse(Read(".izzy/preview.json"))!["personas"]!.AsArray());
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _work, _secrets })
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
