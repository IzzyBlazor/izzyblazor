using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

// A page's title with the app's name, as the head writes it.
public class AppTitleTests : BunitContext
{
    private IRenderedComponent<HeadOutlet>? _head;
    private IRenderedComponent<AppTitle>? _page;

    // One head, as an app has, and the page's AppTitle in place of the last one.
    private string Title(Action<ComponentParameterCollectionBuilder<AppTitle>>? page = null)
    {
        if (_head is null)
        {
            JSInterop.Setup<string>("Blazor._internal.PageTitle.getAndRemoveExistingTitle").SetResult("");
            _head = Render<HeadOutlet>();
        }
        _page?.Dispose();
        _page = Render<AppTitle>(page ?? (p => p.AddChildContent("Deals")));
        return _head.Find("title").TextContent;
    }

    [Fact]
    public void A_title_gets_the_apps_name_as_the_options_say()
    {
        Services.AddIzzyBlazorCore(o => o.AppName = "Izzy CRM");
        Assert.Equal("Deals · Izzy CRM", Title());

        // The home page has the name alone, and one page can leave it out.
        Assert.Equal("Izzy CRM", Title(page: _ => { }));
        Assert.Equal("Deals", Title(page: p => p.AddChildContent("Deals").Add(t => t.ShowAppName, false)));
    }

    [Fact]
    public void The_format_and_the_switch_apply_to_every_title()
    {
        Services.AddIzzyBlazorCore(o => { o.AppName = "Izzy CRM"; o.TitleFormat = "{1}: {0}"; });
        Assert.Equal("Izzy CRM: Deals", Title());
        Assert.Equal("Izzy CRM: Deals", Services.GetRequiredService<IzzyBlazorOptions>().Title("Deals"));

        Services.GetRequiredService<IzzyBlazorOptions>().AppNameInTitle = false;
        Assert.Equal("Deals", Title());

        // A home page is never untitled.
        Assert.Equal("Izzy CRM", Title(_ => { }));
    }

    [Fact]
    public void Without_a_name_it_is_the_pages_title()
    {
        Assert.Equal("Deals", Title());
    }
}
