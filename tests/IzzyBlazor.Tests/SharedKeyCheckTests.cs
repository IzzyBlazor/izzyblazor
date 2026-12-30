using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IzzyBlazor.Tests;

public class SharedKeyCheckTests : BunitContext
{
    private readonly Said _said = new();

    private static RenderFragment Orders(string caption, IReadOnlyList<string> rows, string prefix = "") => builder =>
    {
        builder.OpenComponent<Table<string>>(0);
        builder.SetKey(caption);
        builder.AddComponentParameter(1, "Items", rows);
        builder.AddComponentParameter(2, "PageSize", 5);
        builder.AddComponentParameter(3, "Caption", caption);
        builder.AddComponentParameter(4, "QueryPrefix", prefix);
        builder.AddComponentParameter(5, "Columns", (RenderFragment)(columns =>
        {
            columns.OpenComponent<PropertyColumn<string, int>>(0);
            columns.AddComponentParameter(1, "Property", (System.Linq.Expressions.Expression<Func<string, int>>)(x => x.Length));
            columns.CloseComponent();
        }));
        builder.CloseComponent();
    };

    private void Start(bool interactive)
    {
        Services.AddScoped(_ => new SharedKeyCheck(_said));
        SetRendererInfo(new RendererInfo(interactive ? "Server" : "Static", interactive));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_views_with_the_same_keys_are_named_unless_they_show_the_same_rows(bool interactive)
    {
        Start(interactive);
        string[] rows = ["a", "b"];
        Render(b => { Orders("Orders", rows)(b); Orders("Orders, on a phone", rows)(b); Orders("Returns", ["c"], "returns-")(b); });
        Assert.Empty(_said);

        Render(Orders("Refunds", ["d"]));
        Assert.Contains(_said, m => m.Contains("Table \"Orders\" and Table \"Refunds\"") && m.Contains("?page="));
    }

    // Going from one page to another in an interactive app: each has its own table, and never both.
    [Fact]
    public void A_view_that_takes_anothers_place_isnt_a_clash()
    {
        Start(interactive: true);
        var cut = Render<Host>(p => p.Add(h => h.ChildContent, Orders("Customers", ["a"])));
        cut.Render(p => p.Add(h => h.ChildContent, Orders("Orders", ["b"])));
        Assert.Contains("Orders", cut.Markup);
        Assert.Empty(_said);
    }

    private sealed class Host : ComponentBase
    {
        [Parameter] public RenderFragment? ChildContent { get; set; }

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder) => ChildContent?.Invoke(builder);
    }

    private sealed class Said : List<string>, ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Add(formatter(state, exception));
    }
}
