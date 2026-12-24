using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

// ShowIf: what shows, and that what's hidden doesn't stop the save. The static page's script is checked in a browser.
public class ShowIfTests : BunitContext
{
    public ShowIfTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static List<bool> Hidden(IRenderedComponent<ShowIfProbe> form) =>
        [.. form.FindAll("fieldset.ib-show-if").Select(f => f.HasAttribute("hidden") && f.HasAttribute("disabled"))];

    [Fact]
    public async Task Hidden_fields_dont_stop_the_save_and_shown_ones_do()
    {
        // Awaited: the error summary renders once more after a submit, which can hold up the next event.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var form = Render<ShowIfProbe>();
        Assert.Equal([true, true], Hidden(form));

        await form.Find("form").SubmitAsync();
        Assert.Equal(0, form.Instance.Saved);
        Assert.Single(form.FindAll(".ib-form-errors li"));

        // Fields that show after a failed submit have no errors until they're checked.
        await form.Find("select").ChangeAsync("Transfer");
        Assert.Equal([false, true], Hidden(form));
        Assert.Empty(form.FindAll("[aria-invalid=true]"));

        // The hidden account, share and reason are all wrong; the save handler sees no messages about them.
        await form.Find("select").ChangeAsync("Check");
        await form.Find("form").SubmitAsync();
        Assert.Equal(1, form.Instance.Saved);
        Assert.Equal(0, form.Instance.MessagesOnSave);

        await form.Find("select").ChangeAsync("Wire");
        Assert.Equal([false, true], Hidden(form));
        await form.Find("form").SubmitAsync();
        Assert.Equal(1, form.Instance.Saved);
        Assert.Equal(2, form.FindAll(".ib-form-errors li").Count);
    }

    [Fact]
    public void Either_field_shows_it_and_a_static_page_gets_the_rule()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var form = Render<ShowIfProbe>();
        var rules = form.FindAll("ib-show-if").Select(e => e.GetAttribute("data-ib-rule")).ToList();
        Assert.Equal("""[{"name":"Input.Method","kind":"Text","conditions":[{"op":"in","values":["Transfer","Wire"]}]}]""", rules[0]);
        Assert.Equal("""[{"name":"Input.Limit","kind":"Number","conditions":[{"op":"more","values":["1000"]}]},{"name":"Input.Rush","kind":"Bool","conditions":[{"op":"in","values":["true"]}]}]""", rules[1]);

        form.Instance.Input.Limit = 1000;
        form.Render();
        Assert.Equal([true, true], Hidden(form));
        form.Instance.Input.Limit = 1000.01m;
        form.Render();
        Assert.Equal([true, false], Hidden(form));
        (form.Instance.Input.Limit, form.Instance.Input.Rush) = (null, true);
        form.Render();
        Assert.Equal([true, false], Hidden(form));
    }

    [Fact]
    public async Task A_field_that_is_hidden_counts_as_unanswered_and_a_hidden_list_doesnt_stop_the_save()
    {
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var form = Render<ShowIfRecordProbe>();
        Assert.All(form.FindAll("fieldset.ib-show-if"), f => Assert.True(f.HasAttribute("hidden")));
        await form.Find("form").SubmitAsync();
        Assert.Equal(1, form.Instance.Saved);

        await form.Find("input[type=checkbox]").ChangeAsync(true);
        Assert.All(form.FindAll("fieldset.ib-show-if"), f => Assert.False(f.HasAttribute("hidden")));
        await form.Find("form").SubmitAsync();
        Assert.Equal(1, form.Instance.Saved);

        // In a repeater's row, its field's heading is where the field is.
        form.Instance.Input.Contacts.Add(new());
        form.Render();
        Assert.Equal(["Role", "Title", "Name"], form.FindAll(".ib-repeat-head > span").Select(h => h.TextContent.Trim()).Where(t => t is "Role" or "Title" or "Name"));
    }
}
