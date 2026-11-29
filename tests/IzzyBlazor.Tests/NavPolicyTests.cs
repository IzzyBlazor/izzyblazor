using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

// A nav item or group with a Policy shows only to a user who meets it.
public class NavPolicyTests : BunitContext
{
    private static RenderFragment Menu => builder =>
    {
        builder.OpenComponent<NavItem>(0);
        builder.AddComponentParameter(1, nameof(NavItem.Href), "deals");
        builder.AddComponentParameter(2, nameof(NavItem.ChildContent), (RenderFragment)(b => b.AddContent(0, "Deals")));
        builder.CloseComponent();
        builder.OpenComponent<NavItem>(3);
        builder.AddComponentParameter(4, nameof(NavItem.Href), "settings/audit");
        builder.AddComponentParameter(5, nameof(NavItem.Policy), "Admin");
        builder.AddComponentParameter(6, nameof(NavItem.ChildContent), (RenderFragment)(b => b.AddContent(0, "Audit log")));
        builder.CloseComponent();
        builder.OpenComponent<NavGroup>(7);
        builder.AddComponentParameter(8, nameof(NavGroup.Label), "Settings");
        builder.AddComponentParameter(9, nameof(NavGroup.Policy), "Admin");
        builder.CloseComponent();
    };

    private string[] Shown() => Render<NavMenu>(p => p.Add(m => m.ChildContent, Menu))
        .FindAll(".ib-nav-text").Select(e => e.TextContent).ToArray();

    [Fact]
    public void Items_with_a_policy_show_only_to_users_who_meet_it()
    {
        var auth = AddAuthorization();
        auth.SetAuthorized("Jamie");
        Assert.Equal(["Deals"], Shown());

        auth.SetPolicies("Admin");
        Assert.Equal(["Deals", "Audit log", "Settings"], Shown());
    }

    [Fact]
    public void Without_sign_in_items_with_a_policy_stay_hidden() => Assert.Equal(["Deals"], Shown());
}
