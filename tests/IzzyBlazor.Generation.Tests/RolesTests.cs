using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page roles as a Pro developer uses it: an app with accounts, the Users page and a policy for an Editor
/// role gets the Roles pages; its policies become permissions, the Editor keeps EditPosts through the one-time seed,
/// a policy added after is a permission Admin has (and --role is refused), and the app builds. Record permissions:
/// pages crud made before get their model's (Products.View, …) declared and the izzy set lines that use them, and
/// pages made after ask for their own (Customers.Add, …). A free account is told it's Pro, and a second run changes nothing.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class RolesTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-roles-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_Pro_app_edits_its_roles_permissions()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--auth", "Individual", "--users", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "policy", "add", "EditPosts", "--role", "Editor", "--description", "Write and change posts.").Exit);
        Directory.CreateDirectory(Path.Combine(app, "Models"));
        File.WriteAllText(Path.Combine(app, "Models", "Models.cs"), """
            using System.ComponentModel.DataAnnotations;

            namespace Acme.Models;

            public class Product
            {
                public int Id { get; set; }
                [Required, StringLength(60)] public string Name { get; set; } = "";
                public decimal Price { get; set; }
            }

            public class Customer
            {
                public int Id { get; set; }
                [Required, StringLength(60)] public string Name { get; set; } = "";
                [Required, EmailAddress] public string Email { get; set; } = "";
            }
            """);
        // Made before the Roles page: a list to read, with no policy.
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "add", "crud", "Product", "--mode", "pages", "--actions", "view,add").Exit);

        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "roles").Exit);
        var added = Izzy(app, ItemTier.Pro, "add", "page", "roles");
        Assert.True(added.Exit == 0, added.Error);
        Assert.Contains("given it once, at the app's next start", added.Out);
        Assert.Contains("izzy set Components/Pages/Products/Index.razor --access Products.View", added.Out);

        // The policies are permissions: listed, given to Admin and to roles with the claim, their role rules gone.
        var policies = Read(app, "Security", "Policies.cs");
        Assert.Contains("new(EditPosts, \"Write and change posts\", \"\"),", policies);
        Assert.Contains("new(ManageUsers, \"Manage users and roles\",", policies);
        Assert.Contains("context.User.IsInRole(Roles.Admin) || context.User.HasClaim(Permission.ClaimType, permission.Name)", policies);
        Assert.DoesNotContain("RequireRole", policies);
        Assert.Contains("public sealed record Permission(string Name, string Title, string Description, string? Record = null)", policies);
        Assert.Contains("public const string Add = \"Products.Add\";", policies);
        Assert.Contains("new(Products.View, \"View products\", \"\", \"Products\"),", policies);
        Assert.DoesNotContain("Products.Edit", policies);
        // Who had them before keeps them, once.
        Assert.Contains("(\"Editor\", \"EditPosts\"),", Read(app, "Admin", "PermissionSeed.cs"));
        var program = Read(app, "Program.cs");
        Assert.Contains("await PermissionSeed.ApplyAsync(app.Services);", program);
        Assert.Contains("builder.Services.AddScoped<RoleAdmin>();", program);
        Assert.Contains("<NavItem Href=\"admin/roles\"", Read(app, "Components", "Layout", "MainLayout.razor"));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "roles").Out);

        // A policy added after is a permission Admin has, ticked for other roles on the page.
        Assert.Equal(1, Izzy(app, ItemTier.Pro, "policy", "add", "Publish", "--role", "Editor").Exit);
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "policy", "add", "Publish", "--description", "Publish posts.").Exit);
        Assert.Contains("new(Publish, \"Publish posts\", \"\"),", Read(app, "Security", "Policies.cs"));

        // Made after: the pages ask for the model's own permissions, which Admin has.
        var crud = Izzy(app, ItemTier.Pro, "add", "crud", "Customer", "--mode", "pages");
        Assert.True(crud.Exit == 0, crud.Error);
        Assert.Contains("new(Customers.Delete, \"Delete customers\", \"\", \"Customers\"),", Read(app, "Security", "Policies.cs"));
        Assert.Contains("[Microsoft.AspNetCore.Authorization.Authorize(Policy = \"Customers.View\")]", Read(app, "Components", "Pages", "Customers", "Index.razor"));
        Assert.Contains("IsNew ? \"Customers.Add\" : \"Customers.Edit\"", Read(app, "Components", "Pages", "Customers", "Edit.razor"));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Acme with the Roles pages");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
